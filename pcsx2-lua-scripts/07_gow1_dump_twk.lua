-- GOW1 dc VFS (TWK) tree dump
-- =====================================================================
-- Populates: gow1.dump.twk_tree

local SYS = "Dump"
local read_cstring     = gow1.util.read_cstring
local safe_read32      = gow1.util.safe_read32
local is_valid_ee_addr = gow1.util.is_valid_ee_addr

----------------------------------------------------------------------
-- dc tree constants
----------------------------------------------------------------------
local DC_NODE_TYPES = {
    [1] = "data", [3] = "dir", [4] = "data", [5] = "tmpl", [6] = "tmpl2",
}

local DC_DESC_CONTAINER = {
    [0x002C03D0] = true,
    [0x002BEB60] = true,
}
local DC_DESC_FIELD = {
    [0x002BACF0] = "int32",
    [0x002BAD68] = "int32v",
    [0x002BADE0] = "index",
    [0x002BAE58] = "int16",
    [0x002BAF48] = "int8",
    [0x002BAC78] = "enum",
    [0x002C0290] = "u16",
    [0x002C00B0] = "string",
    [0x002C0128] = "bitfield",
    [0x002BAED0] = "go_ref",
}
local DC_DESC_CALLBACK = 0x002C0430

----------------------------------------------------------------------
-- Helpers
----------------------------------------------------------------------
local function format_dc_name(hash)
    if hash == 0 then return "<root>" end
    local name_str = gow1.hash.names[hash]
    if name_str then return name_str end
    return string.format("0x%08X", hash)
end

local function dc_read_field_value(node_addr, field_type)
    local ok, result = pcall(function()
        local data_ptr = safe_read32(node_addr + 0x18)
        if data_ptr == 0 or not is_valid_ee_addr(data_ptr) then return nil end

        if field_type == "string" then
            local ok2, s = pcall(read_cstring, data_ptr, 64)
            if ok2 and s ~= "" then return string.format('"%s"', s) end
        elseif field_type == "float" then
            local v = mem.read_float(data_ptr)
            if v ~= v then return nil end
            if v == math.floor(v) and math.abs(v) < 1e9 then
                return string.format("%.1f", v)
            end
            return string.format("%.4g", v)
        elseif field_type == "u16" then
            return tostring(mem.read16(data_ptr))
        elseif field_type == "int16" then
            return tostring(mem.read16(data_ptr))
        elseif field_type == "int8" then
            return tostring(mem.read8(data_ptr))
        elseif field_type == "bitfield" then
            return string.format("0x%X", safe_read32(data_ptr))
        elseif field_type == "go_ref" then
            return string.format("@0x%08X", data_ptr)
        else
            return tostring(safe_read32(data_ptr))
        end
        return nil
    end)
    if ok then return result end
    return nil
end

local function dc_collect_linked_children(node_addr)
    local sentinel = safe_read32(node_addr + 0x24)
    if sentinel == 0 or not is_valid_ee_addr(sentinel) then return {} end
    local children = {}
    local entry = safe_read32(sentinel)
    local safety = 0
    while entry ~= 0 and entry ~= sentinel and is_valid_ee_addr(entry) and safety < 500 do
        local child = safe_read32(entry + 8)
        if child ~= 0 and is_valid_ee_addr(child) then
            children[#children + 1] = child
        end
        entry = safe_read32(entry)
        safety = safety + 1
    end
    return children
end

local function dc_collect_array_children(node_addr)
    local child_count  = mem.read16(node_addr + 0x20)
    local children_arr = safe_read32(node_addr + 0x14)
    local children = {}
    if child_count > 0 and child_count < 1000 and children_arr ~= 0 and is_valid_ee_addr(children_arr) then
        for i = 0, child_count - 1 do
            local child = safe_read32(children_arr + i * 4)
            if child ~= 0 and is_valid_ee_addr(child) then
                children[#children + 1] = child
            end
        end
    end
    return children, child_count
end

----------------------------------------------------------------------
-- Recursive tree walk
----------------------------------------------------------------------
local function walk_dc_node(node_addr, depth, counter, lines, visited)
    if depth > 50 or not is_valid_ee_addr(node_addr) then return end
    if counter[1] >= 50000 then return end
    if visited[node_addr] then return end
    visited[node_addr] = true
    counter[1] = counter[1] + 1

    local indent = string.rep("  ", depth)
    local name_hash  = safe_read32(node_addr + 0x00)
    local type_flags = safe_read32(node_addr + 0x08)
    local desc       = safe_read32(node_addr + 0x0C)
    local node_type  = (type_flags >> 1) & 0xF

    local type_name = DC_NODE_TYPES[node_type] or string.format("t%d", node_type)
    local name_str  = format_dc_name(name_hash)

    local desc_field_type = DC_DESC_FIELD[desc]

    if desc_field_type then
        local val = dc_read_field_value(node_addr, desc_field_type)
        local val_str = val and string.format(" = %s", val) or ""
        lines[#lines + 1] = string.format("%s%-6s %-8s %s%s",
            indent, type_name, desc_field_type, name_str, val_str)
    elseif DC_DESC_CONTAINER[desc] then
        local children, child_count = dc_collect_array_children(node_addr)
        lines[#lines + 1] = string.format("%s%-6s %s  children=%d",
            indent, type_name, name_str, child_count)
        for _, child in ipairs(children) do
            walk_dc_node(child, depth + 1, counter, lines, visited)
        end
    elseif desc == DC_DESC_CALLBACK then
        lines[#lines + 1] = string.format("%s%-6s %s",
            indent, type_name, name_str)
    else
        local linked = dc_collect_linked_children(node_addr)
        local array, arr_count = dc_collect_array_children(node_addr)
        local total = #linked + #array
        lines[#lines + 1] = string.format("%s%-6s %s  children=%d",
            indent, type_name, name_str, total)
        for _, child in ipairs(linked) do
            walk_dc_node(child, depth + 1, counter, lines, visited)
        end
        for _, child in ipairs(array) do
            walk_dc_node(child, depth + 1, counter, lines, visited)
        end
    end
end

----------------------------------------------------------------------
-- Dump entry point
----------------------------------------------------------------------
function gow1.dump.twk_tree()
    local root = safe_read32(gow1.addr.DC_ROOT)
    if root == 0 then
        log.warn(SYS, "dc tree not initialized (root=0)")
        return
    end

    local vfs_heap = safe_read32(gow1.addr.DC_VFS_HEAP)
    local heap_info = ""
    if vfs_heap ~= 0 and is_valid_ee_addr(vfs_heap) then
        local zone = mem.zone_find(vfs_heap)
        if zone then
            heap_info = string.format("  VFS heap=0x%08X (%dK)", vfs_heap, zone.size // 1024)
        else
            heap_info = string.format("  VFS heap=0x%08X", vfs_heap)
        end
    end

    log.info(SYS, string.format("=== dc VFS Tree (root @ 0x%08X) ===%s", root, heap_info))

    local lines = {}
    local counter = {0}
    local visited = {}

    walk_dc_node(root, 0, counter, lines, visited)

    for _, line in ipairs(lines) do
        log.info(SYS, "  " .. line)
    end

    log.info(SYS, string.format("\n  Total: %d nodes walked", counter[1]))

    if gow1.twk.resources and #gow1.twk.resources > 0 then
        log.info(SYS, string.format("\n  --- Loaded TWK Resources (%d) ---", #gow1.twk.resources))
        for i, r in ipairs(gow1.twk.resources) do
            log.info(SYS, string.format("    [%d] tag=0x%02X '%s' [%s]", i, r.tag, r.name, r.wad))
        end
    end
end

log.info(SYS, "TWK dump loaded")
