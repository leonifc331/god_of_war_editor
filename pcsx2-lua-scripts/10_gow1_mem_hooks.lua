-- GOW1 memory allocation tracking hooks
-- Installs hooks on the GOW1 memory allocator to track all heap allocations.

ui.set_group("GOW1 Memory")

local NEW_PTR           = 0x0013dc78
local NEW_PTR_EXIT      = 0x0013de1c
local NEW_PTR_HIGH      = 0x0013de28
local NEW_PTR_HIGH_EXIT = 0x0013e078
local FREE_PTR          = 0x0013db98
local NEW_HEAP_ZONE     = 0x0013d710
local NEW_HEAP_ZONE_EXIT= 0x0013d894
local FREE_HEAP_ZONE    = 0x0013d8a0
local NEW_POOL          = 0x0013d910
local NEW_POOL_EXIT     = 0x0013da04
local FREE_POOL         = 0x0013db28
local POOL_NEW_PTR      = 0x0013da10
local POOL_NEW_PTR_EXIT = 0x0013db10
local POOL_FREE_PTR     = 0x0013db18
local POOL_GROW_RET     = 0x0013da58  -- inside PoolNewPtr, after jal NewPtr for grow block

-- Pool allocation failure filters: stack addresses that indicate safe-to-ignore failures
-- Each entry: address (from stack trace) that identifies a known-safe caller
local pool_fail_ignore = {
    [0x0025de04] = "particles",  -- particle allocation, safe to fail
}

-- Check if a stack trace contains any ignored caller
local function pool_fail_is_ignored(stack)
    if not stack then return false end
    for _, addr in ipairs(stack) do
        if pool_fail_ignore[addr] then return true end
    end
    return false
end

-- Format a stack trace as [0xAA <- 0xBB <- ...]
local function format_stack(stack)
    if not stack or #stack == 0 then return "[]" end
    local parts = {}
    for _, addr in ipairs(stack) do
        parts[#parts+1] = string.format("0x%08x", addr)
    end
    return "[" .. table.concat(parts, " <- ") .. "]"
end

-- Pending state tables (entry stores params, exit finalizes region)
local pending = {}   -- slot -> {zone, size, stack}

-- Heap allocator: zone=a0, size=a1, align=a2 -> result=v0
cpu.hook(NEW_PTR, function()
   pending[0] = {zone=reg.a0, size=reg.a1, stack=cpu.capture_stack()}
end)
cpu.hook(NEW_PTR_EXIT, function()
   local p = pending[0]; if not p then return end; pending[0] = nil
   local addr = reg.v0
   if addr == 0 then
       emu.assert("NewPtr failed: size=0x" .. string.format("%x", p.size) .. " zone=0x" .. string.format("%08x", p.zone), p.stack)
       return
   end
   mem.zone_track(addr, p.size, p.zone, "NewPtr", p.stack)
end)

-- NewPtrHigh variant (same params, different slot)
cpu.hook(NEW_PTR_HIGH, function()
   pending[1] = {zone=reg.a0, size=reg.a1, stack=cpu.capture_stack()}
end)
cpu.hook(NEW_PTR_HIGH_EXIT, function()
   local p = pending[1]; if not p then return end; pending[1] = nil
   local addr = reg.v0
   if addr == 0 then
       emu.assert("NewPtrHigh failed: size=0x" .. string.format("%x", p.size) .. " zone=0x" .. string.format("%08x", p.zone), p.stack)
       return
   end
   mem.zone_track(addr, p.size, p.zone, "NewPtrHigh", p.stack)
end)

cpu.hook(FREE_PTR, function() mem.zone_free(reg.a0) end)

-- Heap zones: buffer=a0, size=a1, namePtr=a2 -> zonePtr=v0
cpu.hook(NEW_HEAP_ZONE, function()
   local name = ""
   if reg.a2 ~= 0 then
       name = mem.read_string(reg.a2, 15)
   end
   pending[2] = {buf=reg.a0, size=reg.a1, name=name, stack=cpu.capture_stack()}
end)
cpu.hook(NEW_HEAP_ZONE_EXIT, function()
   local p = pending[2]; if not p then return end; pending[2] = nil
   if reg.v0 == 0 then return end
   local zoneName = (p.name ~= "") and p.name or "Zone"
   mem.zone_track(reg.v0, p.size, 0, zoneName, p.stack)
end)
cpu.hook(FREE_HEAP_ZONE, function()
   local zoneAddr = reg.a0
   if zoneAddr == 0 then return end
   local regions = mem.zones_query({parent=zoneAddr})
   for _, r in ipairs(regions) do mem.zone_free(r.address) end
   mem.zone_free(zoneAddr)
end)

-- Pools: zone=a0, elemSize=a1, count=a2, align=a3 -> poolPtr=v0
-- Note: NewPool internally calls NewPtr which already tracks the allocation.
-- We re-tag the allocation as a Pool with the correct name after it returns.
cpu.hook(NEW_POOL, function()
   pending[3] = {zone=reg.a0, elemSize=reg.a1, count=reg.a2, align=reg.a3, stack=cpu.capture_stack()}
end)
cpu.hook(NEW_POOL_EXIT, function()
   local p = pending[3]; if not p then return end; pending[3] = nil
   if reg.v0 == 0 then return end
   -- The underlying NewPtr already tracked this with the right size.
   -- Just tag it so we know it's a pool and can find elemSize.
   local alloc = mem.zone_find(reg.v0)
   if alloc then
       mem.zone_tag(alloc.address, "pool", "true")
       mem.zone_tag(alloc.address, "elem_size", string.format("0x%x", p.elemSize))
       mem.zone_tag(alloc.address, "name", "Pool(elem=0x" .. string.format("%x", p.elemSize) .. ")")
   end
end)
cpu.hook(FREE_POOL, function()
   local poolAddr = reg.a0
   if poolAddr == 0 then return end
   local items = mem.zones_query({parent=poolAddr})
   for _, r in ipairs(items) do mem.zone_free(r.address) end
   mem.zone_free(poolAddr)
end)

-- Pool allocs: pool=a0 -> ptr=v0
-- Each pool element is tracked as a separate allocation with the correct elem_size.
-- Pool struct: +0x00=magic(0x31415927), +0x04=parent_zone, +0x08=elem_size,
--              +0x0C=align(u16), +0x0E=grow_count(u16), +0x10=free_list, +0x14=alloc_chain
cpu.hook(POOL_NEW_PTR, function()
   local pool = reg.a0
   if pool == 0 then return end
   -- Read elem_size at entry while pool struct is stable
   local elem_size = mem.read32(pool + 0x08)
   pending[4] = {pool=pool, elem_size=elem_size, stack=cpu.capture_stack()}
end)
cpu.hook(POOL_NEW_PTR_EXIT, function()
   local p = pending[4]; if not p then return end; pending[4] = nil
   local addr = reg.v0
   if addr == 0 then
       if not pool_fail_is_ignored(p.stack) then
           log.warn("GOW1", "PoolNewPtr failed: pool=0x" .. string.format("%08x", p.pool)
               .. " stack=" .. format_stack(p.stack))
       end
       return
   end
   local size = p.elem_size
   if size == 0 or size > 0x100000 then size = 4 end  -- fallback
   mem.zone_track(addr, size, p.pool, "PoolItem", p.stack)
end)
cpu.hook(POOL_FREE_PTR, function()
   mem.zone_free(reg.a1)
end)  -- a0=pool, a1=ptr

-- Pool grow: when PoolNewPtr runs out of free slots, it calls NewPtr to allocate
-- a new block. At 0x0013da58 (after jal NewPtr returns), s0=pool, v0=grow block.
-- The NewPtr hook already tracked the raw allocation; re-tag it as a pool grow block.
cpu.hook(POOL_GROW_RET, function()
   pcall(function()
       local pool = reg.s0
       local block = reg.v0
       if block == 0 or pool == 0 then return end
       local alloc = mem.zone_find(block)
       if alloc then
           local elem_size = mem.read32(pool + 0x08)
           mem.zone_tag(alloc.address, "pool_grow", "true")
           mem.zone_tag(alloc.address, "name",
               "PoolGrow(elem=0x" .. string.format("%x", elem_size) .. ")")
       end
   end)
end)

log.info("GOW1", "memory hooks installed")
