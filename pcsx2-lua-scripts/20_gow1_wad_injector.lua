-- GOW1 WAD file injection via Lua io library
-- Intercepts sysFile calls to serve WAD files from a host directory.

ui.set_group("GOW1 WAD Injector")

local OPEN_RESOURCE  = 0x17AD70
local IS_READ_DONE   = 0x17AF78
local READ           = 0x17AFE0
local CLOSE          = 0x17AEE8

-- Magic value stored at sysFile[0] to identify injected files
-- -100 as u32 = 0xFFFFFF9C
local INJECTED_MAGIC = 0xFFFFFF9C

-- WAD directory widget + persistent config
local wad_dir_widget = ui.widget_text("wad_dir", {
   label="WAD Directory",
   browse="dir",
   default=config.get("wad_dir", "")
})
wad_dir_widget:on_change(function(val) config.set("wad_dir", val) end)

local injected = {}  -- sysFileEEPtr -> {data=string, name=string}

cpu.hook(OPEN_RESOURCE, function()
   local dir = wad_dir_widget:get()
   if dir == "" then return end
   local filenamePtr = reg.a1
   if filenamePtr == 0 then return end
   local name = mem.read_string(filenamePtr, 64)
   if name == "" then return end
   -- Try exact filename + .WAD, then uppercase
   local path = dir .. "/" .. name .. ".WAD"
   local f = io.open(path, "rb")
   if not f then
       f = io.open(dir .. "/" .. name:upper() .. ".WAD", "rb")
   end
   if not f then return end
   local data = f:read("*all")
   f:close()
   if not data then return end
   local this = reg.a0
   injected[this] = {data=data, name=name}
   -- Populate sysFile struct
   mem.write32(this + 0x00, INJECTED_MAGIC)
   mem.write32(this + 0x04, reg.a2 | 0x200)
   mem.write32(this + 0x08, #data)
   mem.write32(this + 0x0c, 0)
   log.info("WAD", "Opened: " .. name .. " (" .. #data .. " bytes)")
   reg.v0 = 1
   emu.skip_block()
end)

cpu.hook(READ, function()
   local this = reg.a0
   if mem.read32(this) ~= INJECTED_MAGIC then return end
   local inj = injected[this]
   if not inj then return end
   local pos = mem.read32(this + 0x0c)
   local amount = reg.a2
   local remaining = #inj.data - pos
   if amount > remaining then amount = remaining end
   if amount > 0 then
       mem.write_bytes(reg.a1, inj.data, pos, amount)
       mem.write32(this + 0x0c, pos + amount)
   end
   reg.v0 = amount
   emu.skip_block()
end)

cpu.hook(IS_READ_DONE, function()
   if mem.read32(reg.a0) ~= INJECTED_MAGIC then return end
   reg.v0 = 1
   emu.skip_block()
end)

cpu.hook(CLOSE, function()
   local this = reg.a0
   if mem.read32(this) ~= INJECTED_MAGIC then return end
   local inj = injected[this]
   if inj then
       log.info("WAD", "Closed: " .. inj.name)
       injected[this] = nil
   end
   mem.write32(this, 0xFFFFFFFF)
   emu.skip_block()
end)

log.info("WAD", "GOW1 WAD injector hooks installed")
