-- GOW1 DMA per-frame capture state machine
-- =====================================================================
-- Populates: gow1.dma.frame_tick, gow1.dma.frame_arm, gow1.dma.dump_at

local SYS = "DMA"
local safe_read32        = gow1.util.safe_read32
local is_valid_ee_addr   = gow1.util.is_valid_ee_addr
local EE_RAM_MAX         = gow1.addr.EE_RAM_MAX
local DMA_ID_NAMES       = gow1.dma.DMA_ID_NAMES
local VIF_CMD_NAMES      = gow1.dma.VIF_CMD_NAMES
local UNPACK_FMT         = gow1.dma.UNPACK_FMT
local lookup_alloc_name  = gow1.dma.lookup_alloc_name
local tag_data_region    = gow1.dma.tag_data_region
local vifcode_data_bytes = gow1.dma.vifcode_data_bytes
local decode_vifcode     = gow1.dma.decode_vifcode
local format_vif_packets = gow1.dma.format_vif_packets

local function protected_call(fn, ...)
    local ok, err = pcall(fn, ...)
    if not ok then log.error(SYS, "error: " .. tostring(err)) end
end

----------------------------------------------------------------------
-- One-shot DMA dump at address
----------------------------------------------------------------------
function gow1.dma.dump_at(addr_str, show_vif)
    local addr = type(addr_str) == "string"
        and (tonumber(addr_str, 16) or tonumber(addr_str))
        or  addr_str
    if not addr then log.warn(SYS, "Usage: dma_dump_at(0x...)"); return end
    protected_call(function()
        local tags, total_qwc = gow1.dma.walk_chain(addr)
        log.info(SYS, gow1.dma.format_chain(tags, total_qwc, addr, true, show_vif))
    end)
end

----------------------------------------------------------------------
-- Per-frame DMA capture
----------------------------------------------------------------------
-- States: "idle" -> "armed" -> "capturing" -> output -> "idle"
gow1.dma.frame_state = "idle"
local _dma_frame_kicks = {}
local _dma_frame_file = nil

local function dma_frame_on_kick(channel, first_loc, stack)
    if gow1.dma.frame_state ~= "capturing" then return end
    local ok, err = pcall(function()
        local dma_tags, total_qwc = gow1.dma.walk_chain(first_loc)
        local tag_entries = {}
        local addr_cache = {}
        for i, t in ipairs(dma_tags) do
            local entry = {tag = t, vif_packets = nil, annotations = {}}
            if t.tag_addr ~= 0 and (t.id == 0 or t.id == 3 or t.id == 4 or t.id == 5) then
                if addr_cache[t.tag_addr] == nil then
                    addr_cache[t.tag_addr] = lookup_alloc_name(t.tag_addr) or false
                end
                if addr_cache[t.tag_addr] then
                    entry.annotations[#entry.annotations + 1] = {
                        addr = t.tag_addr, name = addr_cache[t.tag_addr]
                    }
                end
            end
            if not addr_cache[t.addr] then
                addr_cache[t.addr] = lookup_alloc_name(t.addr) or false
            end
            if addr_cache[t.addr] then
                entry.annotations[#entry.annotations + 1] = {
                    addr = t.addr, name = addr_cache[t.addr]
                }
            end
            if t.qwc > 0 then
                local da, ds = tag_data_region(t)
                if da and ds > 0 then
                    entry.vif_data_addr = da
                    entry.vif_data_size = ds
                    if da < EE_RAM_MAX then
                        local preview_size = math.min(ds, 16)
                        local pw = {}
                        for b = 0, preview_size - 1, 4 do
                            pw[#pw + 1] = string.format("%08X", safe_read32(da + b))
                        end
                        entry.data_preview = table.concat(pw, " ")
                    end
                    if da < EE_RAM_MAX then
                        local tte = 0
                        if t.vif0 ~= 0 then tte = tte + vifcode_data_bytes(t.vif0) end
                        if t.vif1 ~= 0 then tte = tte + vifcode_data_bytes(t.vif1) end
                        entry.vif_tte = tte
                        if tte < ds then
                            local vok, pkts = pcall(gow1.dma.parse_vif, da, ds, tte)
                            if vok and #pkts > 0 then
                                entry.vif_packets = pkts
                                entry.vif_base = da
                            end
                        end
                        if not addr_cache[da] then
                            addr_cache[da] = lookup_alloc_name(da) or false
                        end
                        if addr_cache[da] and not addr_cache[t.addr] then
                            entry.annotations[#entry.annotations + 1] = {
                                addr = da, name = addr_cache[da]
                            }
                        end
                    end
                end
            end
            tag_entries[#tag_entries + 1] = entry
        end
        _dma_frame_kicks[#_dma_frame_kicks + 1] = {
            channel = channel, first_loc = first_loc,
            total_qwc = total_qwc, tag_count = #dma_tags,
            entries = tag_entries, stack = stack,
        }
    end)
    if not ok then
        log.warn(SYS, "DMA frame capture error: " .. tostring(err))
    end
end

local function dma_frame_format(kicks, emit)
    local total_tags = 0
    local total_qwc = 0
    for _, k in ipairs(kicks) do
        total_tags = total_tags + k.tag_count
        total_qwc = total_qwc + k.total_qwc
    end

    emit(string.format(
        "=== DMA Frame Dump: %d kicks, %d tags, %d QWC (%d KB) ===",
        #kicks, total_tags, total_qwc, total_qwc * 16 // 1024))

    for ki, kick in ipairs(kicks) do
        local caller = ""
        if kick.stack and kick.stack.frames then
            local addrs = {}
            for fi, f in ipairs(kick.stack.frames) do
                if fi > 4 then break end
                addrs[#addrs + 1] = string.format("0x%08X", f)
            end
            caller = "  stack=[" .. table.concat(addrs, ",") .. "]"
        end

        emit(string.format(
            "\n  --- Kick %d/%d  ch=%d  @ 0x%08X  (%d tags, %d QWC)%s ---",
            ki, #kicks, kick.channel, kick.first_loc, kick.tag_count, kick.total_qwc, caller))

        for ei, entry in ipairs(kick.entries) do
            local t = entry.tag
            local ind = string.rep("  ", t.depth)
            local line = string.format("    %s%3d @0x%08X  %-4s %5d  0x%08X %d  %08X %08X",
                ind, ei - 1, t.addr, DMA_ID_NAMES[t.id] or "???", t.qwc,
                t.tag_addr, t.irq, t.vif0, t.vif1)

            if t.vif0 ~= 0 or t.vif1 ~= 0 then
                local vp = {}
                for _, vw in ipairs({t.vif0, t.vif1}) do
                    if vw ~= 0 then
                        local vc = (vw >> 24) & 0x7F
                        if (vc & 0x60) == 0x60 then
                            local vnvl = vc & 0x0F
                            local fmt = UNPACK_FMT[vnvl] or "?"
                            vp[#vp+1] = string.format("UNPACK_%s(n=%d,a=%d)",
                                fmt, (vw>>16)&0xFF, vw&0x3FF)
                        elseif VIF_CMD_NAMES[vc] then
                            vp[#vp+1] = VIF_CMD_NAMES[vc]
                        end
                    end
                end
                if #vp > 0 then line = line .. "  [" .. table.concat(vp, ",") .. "]" end
            end

            if #entry.annotations > 0 then
                local ann = entry.annotations[1]
                line = line .. "  <- " .. ann.name
            end

            if entry.data_preview then
                local da = entry.vif_data_addr or 0
                line = line .. string.format("  {%s} @0x%08X", entry.data_preview, da)
            end

            emit(line)

            if t.qwc > 0 then
                local vi = "      " .. string.rep("  ", t.depth)
                for ti, vw in ipairs({t.vif0, t.vif1}) do
                    if vw ~= 0 then
                        local pkt = decode_vifcode(vw, 0)
                        local tte_line = string.format("%svif%d: %s", vi, ti-1, pkt.name)
                        if pkt.detail then tte_line = tte_line .. "  " .. pkt.detail end
                        if pkt.data_bytes > 0 then
                            tte_line = tte_line .. string.format("  (%d bytes from data)", pkt.data_bytes)
                        end
                        emit(tte_line)
                    end
                end
                if entry.vif_packets and #entry.vif_packets > 0 then
                    for _, vl in ipairs(format_vif_packets(entry.vif_packets, entry.vif_base, vi)) do
                        emit(vl)
                    end
                end
            end
        end
    end

    emit("\n=== End DMA Frame Dump ===")
end

local function dma_frame_output()
    dma_frame_format(_dma_frame_kicks, function(msg) log.info(SYS, msg) end)
end

local function dma_frame_output_to_file(path)
    local f = io.open(path, "w")
    if not f then
        log.error(SYS, "Cannot open " .. path)
        return
    end
    dma_frame_format(_dma_frame_kicks, function(msg) f:write(msg .. "\n") end)
    f:close()
    log.info(SYS, string.format("DMA frame dump saved to %s (%d kicks)", path, #_dma_frame_kicks))
end

function gow1.dma.frame_tick()
    if gow1.dma.frame_state == "armed" then
        _dma_frame_kicks = {}
        gow1.dma.kick_callback = dma_frame_on_kick
        gow1.dma.frame_state = "capturing"
        log.info(SYS, "DMA frame capture started")
    elseif gow1.dma.frame_state == "capturing" then
        gow1.dma.kick_callback = nil
        gow1.dma.frame_state = "idle"
        log.info(SYS, string.format("DMA frame capture done: %d kicks collected", #_dma_frame_kicks))
        if _dma_frame_file then
            protected_call(dma_frame_output_to_file, _dma_frame_file)
            _dma_frame_file = nil
        else
            protected_call(dma_frame_output)
        end
        _dma_frame_kicks = {}
    end
end

function gow1.dma.frame_arm(file_path)
    if gow1.dma.frame_state ~= "idle" then
        log.warn(SYS, "DMA dump already " .. gow1.dma.frame_state)
        return
    end
    _dma_frame_file = file_path
    gow1.dma.frame_state = "armed"
    if file_path then
        log.info(SYS, "DMA frame dump armed -> " .. file_path)
    else
        log.info(SYS, "DMA frame dump armed (will capture next frame)")
    end
end

log.info(SYS, "DMA capture loaded")
