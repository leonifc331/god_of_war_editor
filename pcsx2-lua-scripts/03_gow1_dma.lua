-- GOW1 DMA chain walking, VIF decoding, and formatting
-- =====================================================================
-- Populates: gow1.dma.walk_chain, gow1.dma.parse_vif, gow1.dma.format_chain

local SYS = "DMA"
local safe_read32      = gow1.util.safe_read32
local is_valid_ee_addr = gow1.util.is_valid_ee_addr
local EE_RAM_MAX       = gow1.addr.EE_RAM_MAX

----------------------------------------------------------------------
-- DMA constants
----------------------------------------------------------------------
local DMA_ID_NAMES = {
    [0]="refe",[1]="cnt",[2]="next",[3]="ref",
    [4]="refs",[5]="call",[6]="ret",[7]="end",
}

local VIF_CMD_NAMES = {
    [0x00]="NOP",    [0x01]="STCYCL", [0x02]="OFFSET",[0x03]="BASE",
    [0x04]="ITOP",   [0x05]="STMOD",  [0x06]="MSKPATH3",[0x07]="MARK",
    [0x10]="FLUSHE", [0x11]="FLUSH",  [0x13]="FLUSHA",
    [0x14]="MSCAL",  [0x15]="MSCALF",[0x17]="MSCNT",
    [0x20]="STMASK", [0x30]="STROW",  [0x31]="STCOL",
    [0x4A]="MPG",    [0x50]="DIRECT", [0x51]="DIRECTHL",
}
local UNPACK_FMT = {
    [0x0]="S-32",[0x1]="S-16",[0x2]="S-8",
    [0x4]="V2-32",[0x5]="V2-16",[0x6]="V2-8",
    [0x8]="V3-32",[0x9]="V3-16",[0xA]="V3-8",
    [0xC]="V4-32",[0xD]="V4-16",[0xE]="V4-8",[0xF]="V4-5",
}
local VL_BYTES = {[0]=4,[1]=2,[2]=1,[3]=2}
local VN_ELEMS = {[0]=1,[1]=2,[2]=3,[3]=4}

-- Export for use by dma_capture formatting
gow1.dma.DMA_ID_NAMES = DMA_ID_NAMES
gow1.dma.VIF_CMD_NAMES = VIF_CMD_NAMES
gow1.dma.UNPACK_FMT = UNPACK_FMT

----------------------------------------------------------------------
-- DMA chain walker
----------------------------------------------------------------------
function gow1.dma.walk_chain(start_addr, max_tags)
    max_tags = max_tags or 2000
    local tags = {}
    local ret_stack = {}
    local addr = start_addr
    local total_qwc = 0

    while addr ~= 0 and (addr & 0xF) == 0 and addr < EE_RAM_MAX and #tags < max_tags do
        local cmd0 = safe_read32(addr)
        local cmd1 = safe_read32(addr + 4)
        local qwc      = cmd0 & 0xFFFF
        local id       = (cmd0 >> 28) & 0x7
        local irq      = (cmd0 >> 31) & 0x1
        local tag_addr = cmd1 & 0x7FFFFFFF

        tags[#tags + 1] = {
            addr = addr, id = id, qwc = qwc, irq = irq,
            tag_addr = tag_addr,
            vif0 = safe_read32(addr + 8), vif1 = safe_read32(addr + 12),
            depth = #ret_stack,
        }
        total_qwc = total_qwc + qwc

        if     id == 0 then break
        elseif id == 1 then addr = addr + 0x10 + qwc * 0x10
        elseif id == 2 then addr = tag_addr
        elseif id == 3 or id == 4 then addr = addr + 0x10
        elseif id == 5 then
            ret_stack[#ret_stack + 1] = addr + 0x10 + qwc * 0x10
            addr = tag_addr
        elseif id == 6 then
            if #ret_stack > 0 then
                addr = ret_stack[#ret_stack]; ret_stack[#ret_stack] = nil
            else break end
        elseif id == 7 then break
        else break end
    end

    return tags, total_qwc
end

----------------------------------------------------------------------
-- VIF decoding
----------------------------------------------------------------------
local function unpack_dwords(vn, vl, num)
    if vn == 3 and vl == 3 then return math.ceil(num * 2 / 4) end
    return math.ceil(num * VN_ELEMS[vn] * VL_BYTES[vl] / 4)
end

local function vifcode_data_bytes(w)
    local cmd = (w >> 24) & 0x7F
    local num = (w >> 16) & 0xFF
    local imm = w & 0xFFFF
    if cmd == 0 then return 0 end
    if (cmd & 0x60) == 0x60 then
        local vn, vl = ((cmd & 0x0F) >> 2) & 3, (cmd & 0x0F) & 3
        return unpack_dwords(vn, vl, num == 0 and 256 or num) * 4
    end
    if cmd == 0x20 then return 4 end
    if cmd == 0x30 or cmd == 0x31 then return 16 end
    if cmd == 0x4A then return (num == 0 and 256 or num) * 8 end
    if cmd == 0x50 or cmd == 0x51 then return imm * 16 end
    return 0
end

-- Export for dma_capture
gow1.dma.vifcode_data_bytes = vifcode_data_bytes

local function decode_vifcode(w, pos)
    local cmd = (w >> 24) & 0x7F
    local num = (w >> 16) & 0xFF
    local imm = w & 0xFFFF
    local pkt = {offset=pos, raw=w, cmd=cmd, num=num, imm=imm,
                 irq=(w>>31)&1, data_bytes=vifcode_data_bytes(w)}
    if (cmd & 0x60) == 0x60 then
        local vnvl = cmd & 0x0F
        local fmt = UNPACK_FMT[vnvl] or string.format("?%X", vnvl)
        pkt.name   = string.format("UNPACK %s%s", fmt, ((cmd>>4)&1)==1 and " M" or "")
        pkt.detail = string.format("addr=%d flg=%d usn=%d num=%d",
            imm&0x3FF, (imm>>15)&1, (imm>>14)&1, num==0 and 256 or num)
    elseif VIF_CMD_NAMES[cmd] then
        pkt.name = VIF_CMD_NAMES[cmd]
        if     cmd == 0x01 then pkt.detail = string.format("CL=%d WL=%d", imm&0xFF, (imm>>8)&0xFF)
        elseif cmd == 0x02 then pkt.detail = string.format("offset=%d", imm&0x3FF)
        elseif cmd == 0x03 then pkt.detail = string.format("base=%d", imm&0x3FF)
        elseif cmd == 0x04 then pkt.detail = string.format("itop=%d", imm&0x3FF)
        elseif cmd == 0x05 then pkt.detail = string.format("mode=%d", imm&3)
        elseif cmd == 0x07 then pkt.detail = string.format("mark=0x%04X", imm)
        elseif cmd == 0x14 or cmd == 0x15 then pkt.detail = string.format("exec_addr=%d", imm)
        elseif cmd == 0x4A then pkt.detail = string.format("vu_addr=%d num=%d", imm, num==0 and 256 or num)
        elseif cmd == 0x50 or cmd == 0x51 then pkt.detail = string.format("size=%d QW", imm)
        end
    else
        pkt.name = string.format("CMD_%02X", cmd)
    end
    return pkt
end

-- Export for dma_capture
gow1.dma.decode_vifcode = decode_vifcode

function gow1.dma.parse_vif(data_addr, data_size, tte_skip)
    tte_skip = tte_skip or 0
    local packets = {}
    local pos = tte_skip
    while pos < data_size do
        local wa = data_addr + pos
        if wa >= EE_RAM_MAX then break end
        local pkt = decode_vifcode(safe_read32(wa), pos)
        packets[#packets + 1] = pkt
        pos = pos + 4 + pkt.data_bytes
    end
    return packets
end

----------------------------------------------------------------------
-- Annotation helpers
----------------------------------------------------------------------
local function lookup_alloc_name(addr)
    if addr == 0 or addr >= EE_RAM_MAX then return nil end
    local alloc = mem.zone_find_containing(addr)
    if not alloc then return nil end
    local name   = alloc.tags and alloc.tags.name
    local server = alloc.tags and alloc.tags.server
    if name then
        local off = addr - alloc.address
        return off > 0
            and string.format("%s(%s)+0x%X", name, server or "?", off)
            or  string.format("%s(%s)", name, server or "?")
    end
    return string.format("zone@0x%08X+0x%X", alloc.address, addr - alloc.address)
end

-- Export for dma_capture
gow1.dma.lookup_alloc_name = lookup_alloc_name

local function tag_data_region(t)
    if t.id == 1 or t.id == 5 or t.id == 6 or t.id == 7 then
        return t.addr + 0x10, t.qwc * 0x10
    elseif t.id == 0 or t.id == 3 or t.id == 4 then
        return t.tag_addr, t.qwc * 0x10
    elseif t.id == 2 then
        return t.addr + 0x10, t.qwc * 0x10
    end
    return nil, 0
end

-- Export for dma_capture
gow1.dma.tag_data_region = tag_data_region

local function format_vif_packets(packets, base_addr, indent)
    local lines = {}
    for _, p in ipairs(packets) do
        local a = base_addr + p.offset
        local irq_s = p.irq == 1 and " IRQ" or ""
        local line
        if p.detail then
            line = string.format("%s@0x%08X  %08X  %-20s %s%s",
                indent, a, p.raw, p.name, p.detail, irq_s)
        else
            line = string.format("%s@0x%08X  %08X  %s%s",
                indent, a, p.raw, p.name, irq_s)
        end
        lines[#lines + 1] = line
        if p.data_bytes > 0 then
            local da = base_addr + p.offset + 4
            local sz = p.data_bytes
            if da + sz <= EE_RAM_MAX then
                for row = 0, sz - 1, 16 do
                    local dwords = {}
                    for col = 0, 12, 4 do
                        if row + col < sz then
                            dwords[#dwords + 1] = string.format("%08X", safe_read32(da + row + col))
                        end
                    end
                    lines[#lines + 1] = string.format("%s  %04X: %s",
                        indent, row, table.concat(dwords, " "))
                end
            end
        end
    end
    return lines
end

-- Export for dma_capture
gow1.dma.format_vif_packets = format_vif_packets

----------------------------------------------------------------------
-- DMA formatting
----------------------------------------------------------------------
function gow1.dma.format_chain(tags, total_qwc, start_addr, annotate, show_vif)
    local lines = {}
    lines[#lines+1] = string.format(
        "DMA Chain @ 0x%08X  (%d tags, %d QWC = %d bytes)\n",
        start_addr, #tags, total_qwc, total_qwc * 16)
    lines[#lines+1] = string.format("  %-4s @%-10s  %-4s %6s  %-10s %s  %-10s %-10s",
        "Idx","Address","ID","QWC","ADDR","I","VIF0","VIF1")
    lines[#lines+1] = "  " .. string.rep("-", 80)

    local addr_cache = {}
    for i, t in ipairs(tags) do
        local ind = string.rep(" ", t.depth * 2)
        local line = string.format("  %s%3d @0x%08X  %-4s %5d  0x%08X %d  %08X %08X",
            ind, i-1, t.addr, DMA_ID_NAMES[t.id] or "???", t.qwc,
            t.tag_addr, t.irq, t.vif0, t.vif1)

        if annotate then
            if (t.vif0 ~= 0 or t.vif1 ~= 0) then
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

            local ann = nil
            if t.tag_addr ~= 0 and (t.id == 0 or t.id == 3 or t.id == 4 or t.id == 5) then
                local k = t.tag_addr
                if addr_cache[k] == nil then addr_cache[k] = lookup_alloc_name(k) or false end
                ann = addr_cache[k] or nil
            end
            if not ann and t.qwc > 0 and (t.id == 1 or t.id == 2 or t.id == 6 or t.id == 7) then
                local k = t.addr
                if addr_cache[k] == nil then addr_cache[k] = lookup_alloc_name(k) or false end
                ann = addr_cache[k] or nil
            end
            if ann then line = line .. "  <- " .. ann end
        end

        lines[#lines+1] = line

        if show_vif and t.qwc > 0 then
            local da, ds = tag_data_region(t)
            if da and ds > 0 and da < EE_RAM_MAX then
                local tte = 0
                if t.vif0 ~= 0 then tte = tte + vifcode_data_bytes(t.vif0) end
                if t.vif1 ~= 0 then tte = tte + vifcode_data_bytes(t.vif1) end
                local vi = "      " .. string.rep(" ", t.depth * 2)
                if tte > 0 and tte <= ds then
                    lines[#lines+1] = string.format("%s(TTE consumes %d bytes)", vi, tte)
                end
                local ok, pkts = pcall(gow1.dma.parse_vif, da, ds, tte)
                if ok and #pkts > 0 then
                    for _, vl in ipairs(format_vif_packets(pkts, da, vi)) do
                        lines[#lines+1] = vl
                    end
                end
            end
        end
    end
    return table.concat(lines, "\n")
end

log.info(SYS, "DMA parser loaded")
