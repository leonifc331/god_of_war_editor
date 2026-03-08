-- GOW1 WAD tree and game object dumps
-- =====================================================================
-- Populates: gow1.dump.wad_tree, gow1.dump.game_objects

local SYS = "Dump"
local read_cstring     = gow1.util.read_cstring
local safe_read32      = gow1.util.safe_read32
local is_valid_ee_addr = gow1.util.is_valid_ee_addr
local SERVER_NAMES     = gow1.server.NAMES
local EE_RAM_MAX       = gow1.addr.EE_RAM_MAX

----------------------------------------------------------------------
-- wadContext tree dump
----------------------------------------------------------------------
local function wad_ctx_name(ctx_addr)
    if ctx_addr == 0 or not is_valid_ee_addr(ctx_addr) then return "?" end
    local heap_ptr = safe_read32(ctx_addr + 0x74)
    if heap_ptr ~= 0 and is_valid_ee_addr(heap_ptr) then
        local n = read_cstring(heap_ptr + 0x28, 15)
        if n ~= "" then return n end
    end
    return string.format("0x%08X", ctx_addr)
end

local function dynastring_count(db_addr)
    if db_addr == 0 or not is_valid_ee_addr(db_addr) then return 0 end
    local root = safe_read32(db_addr + 4)
    local pool_base, nil_addr = gow1.rbtree.get_globals()
    if root == 0 or root == nil_addr then return 0 end
    return gow1.rbtree.traverse(root, pool_base, nil_addr, function() end)
end

function gow1.dump.wad_tree()
    local reg_ptr = gow1.server.get_svr_registered()
    local wad_svr = safe_read32(reg_ptr + 27 * 4)
    if wad_svr == 0 then log.warn(SYS, "WadServer not registered"); return end

    log.info(SYS, string.format("=== WAD Context Tree (WadServer @ 0x%08X) ===", wad_svr))

    local client_arrays = safe_read32(wad_svr + 0x24)
    local active_slot   = safe_read32(wad_svr + 0x44)
    local slot_base = client_arrays + active_slot * 0xC
    local arr_ptr   = safe_read32(slot_base)
    local arr_count = safe_read32(slot_base + 4)

    log.info(SYS, string.format("  active_slot=%d  %d contexts", active_slot, arr_count))

    for j = 0, arr_count - 1 do
        local ctx_addr = safe_read32(arr_ptr + j * 4)
        if ctx_addr == 0 or not is_valid_ee_addr(ctx_addr) then goto wad_continue end

        local name = wad_ctx_name(ctx_addr)
        local db_addr = safe_read32(ctx_addr + 0x4C)
        local heap_ptr = safe_read32(ctx_addr + 0x74)

        local db_count = 0
        if db_addr ~= 0 and is_valid_ee_addr(db_addr) and db_addr ~= wad_svr then
            db_count = dynastring_count(db_addr)
        end

        local heap_info = ""
        if heap_ptr ~= 0 and heap_ptr ~= 0xFFFFFFFF and is_valid_ee_addr(heap_ptr) then
            local zone = mem.zone_find(heap_ptr)
            if zone then
                heap_info = string.format(" heap=0x%X(%dK)", heap_ptr, zone.size // 1024)
            end
        end

        local deps = {}
        for c = 0, 5 do
            local child = safe_read32(ctx_addr + 0x50 + c * 4)
            if child == 0 or not is_valid_ee_addr(child) then break end
            deps[#deps + 1] = wad_ctx_name(child)
        end
        local dep_str = #deps > 0 and (" deps=[" .. table.concat(deps, ",") .. "]") or ""

        log.info(SYS, string.format("  [%2d] %-16s @ 0x%08X  db=%d%s%s",
            j, name, ctx_addr, db_count, heap_info, dep_str))

        ::wad_continue::
    end

    local root_db = safe_read32(gow1.addr.ROOT_DYNASTRING)
    if root_db ~= 0 then
        local count = dynastring_count(root_db)
        log.info(SYS, string.format("  Root DynaStringDB @ 0x%08X: %d entries", root_db, count))
    end
end

----------------------------------------------------------------------
-- Game object dump
----------------------------------------------------------------------
local function read_go_clients(go_addr)
    local clients = {}
    for s = 0, 12 do
        local slot_val = safe_read32(go_addr + 0xC0 + s * 4)
        if slot_val ~= 0 and is_valid_ee_addr(slot_val) then
            local cb = slot_val - 0x14
            if cb > 0 and is_valid_ee_addr(cb) then
                local sid = mem.read16(cb)
                clients[#clients + 1] = SERVER_NAMES[sid] or string.format("svr%d", sid)
            end
        end
    end
    return clients
end

local function read_go_info(go_addr)
    if go_addr == 0 or not is_valid_ee_addr(go_addr) then return nil end
    local parm_ptr = safe_read32(go_addr + 0x1C)
    if parm_ptr == 0 or not is_valid_ee_addr(parm_ptr) then return nil end

    local inst_data = parm_ptr + 0x08
    local magic = safe_read32(inst_data)
    local proto_name = read_cstring(inst_data + 0x04, 24)
    local go_id = mem.read16(inst_data + 0x1C)
    local go_flags = mem.read16(inst_data + 0x1E)
    local pos_x = mem.read_float(inst_data + 0x20)
    local pos_y = mem.read_float(inst_data + 0x24)
    local pos_z = mem.read_float(inst_data + 0x28)
    local parent_goid = mem.read16(inst_data + 0x58)
    local parent_joint = mem.read16(inst_data + 0x5A)

    local rt_flags = safe_read32(go_addr + 0xBC)
    local uflags = safe_read32(go_addr + 0xF8)
    local parm_id = safe_read32(parm_ptr)
    local type_str = (parm_id & 0x20000) ~= 0 and "dyn" or ((parm_id & 0x40000) ~= 0 and "sta" or "unk")

    local skel_ptr = safe_read32(go_addr + 0x104)
    local num_joints = 0
    if skel_ptr ~= 0 and is_valid_ee_addr(skel_ptr) then
        num_joints = mem.read16(skel_ptr + 0x5C)
    end

    local clients = read_go_clients(go_addr)

    local alloc = mem.zone_find(go_addr)
    local is_pool = false
    if alloc then
        is_pool = alloc.name ~= nil and alloc.name:find("PoolItem") ~= nil
    end

    return {
        addr = go_addr,
        parm = parm_ptr,
        proto = proto_name,
        id = go_id,
        flags = go_flags,
        rt_flags = rt_flags,
        uflags = uflags,
        type = type_str,
        px = pos_x, py = pos_y, pz = pos_z,
        parent_goid = parent_goid,
        parent_joint = parent_joint,
        skel = skel_ptr,
        num_joints = num_joints,
        clients = clients,
        pool = is_pool,
    }
end

local function collect_go_children(root_obj, go_list, limit)
    local child_list_ptr = safe_read32(root_obj + 0xb4)
    if child_list_ptr == 0 or not is_valid_ee_addr(child_list_ptr) then return end
    local head = child_list_ptr
    local node = safe_read32(head)
    local count = 0
    while node ~= head and node ~= 0 and is_valid_ee_addr(node) and count < limit do
        local go_ptr = safe_read32(node + 8)
        if go_ptr ~= 0 and is_valid_ee_addr(go_ptr) then
            local info = read_go_info(go_ptr)
            if info then
                go_list[#go_list + 1] = info
            end
        end
        node = safe_read32(node)
        count = count + 1
    end
end

function gow1.dump.game_objects()
    local reg_ptr = gow1.server.get_svr_registered()
    local go_svr = safe_read32(reg_ptr + 1 * 4)
    if go_svr == 0 then log.warn(SYS, "GOServer not registered"); return end

    log.info(SYS, string.format("=== Game Objects (GOServer @ 0x%08X) ===", go_svr))

    local client_arrays = safe_read32(go_svr + 0x24)
    local active_slot   = safe_read32(go_svr + 0x44)
    local slot_base     = client_arrays + active_slot * 0xC
    local arr_ptr       = safe_read32(slot_base)
    local arr_count     = safe_read32(slot_base + 4)

    local total_count = 0

    for j = 0, arr_count - 1 do
        local ctx_addr = safe_read32(arr_ptr + j * 4)
        if ctx_addr ~= 0 and is_valid_ee_addr(ctx_addr) then
            local root_obj = safe_read32(ctx_addr + 0x28)
            if root_obj ~= 0 and is_valid_ee_addr(root_obj) then
                local go_list = {}
                collect_go_children(root_obj, go_list, 500)

                if #go_list > 0 then
                    local go_pool = safe_read32(ctx_addr + 0x8C)
                    local pool_alloc = mem.zone_find(go_pool)
                    local pool_info = ""
                    if pool_alloc then
                        pool_info = string.format(" pool=0x%08X(%s)", go_pool, pool_alloc.name or "?")
                    end

                    local ctx_name = ""
                    local iff_ptr = safe_read32(ctx_addr + 0x7C)
                    if iff_ptr ~= 0 and is_valid_ee_addr(iff_ptr) then
                        local alloc = mem.zone_find(iff_ptr)
                        if alloc and alloc.tags and alloc.tags.name then
                            ctx_name = alloc.tags.name
                        end
                    end

                    local wad_name = ""
                    local wad_ctx = safe_read32(ctx_addr + 0x88)
                    if wad_ctx ~= 0 and is_valid_ee_addr(wad_ctx) then
                        local hp = safe_read32(wad_ctx + 0x74)
                        if hp ~= 0 and is_valid_ee_addr(hp) then
                            local ok_w, wn = pcall(read_cstring, hp + 0x28, 15)
                            if ok_w and wn ~= "" then wad_name = wn end
                        end
                    end

                    local names_str = ""
                    if ctx_name ~= "" and wad_name ~= "" then
                        names_str = string.format(" %s [%s]", ctx_name, wad_name)
                    elseif ctx_name ~= "" then
                        names_str = " " .. ctx_name
                    elseif wad_name ~= "" then
                        names_str = string.format(" [%s]", wad_name)
                    end

                    log.info(SYS, string.format(
                        "\n  --- Context[%d] @ 0x%08X%s  (%d objects)%s ---",
                        j, ctx_addr, names_str, #go_list, pool_info))

                    local go_by_id = {}
                    for _, go in ipairs(go_list) do
                        go_by_id[go.id] = go
                    end

                    table.sort(go_list, function(a, b) return a.id < b.id end)

                    for _, go in ipairs(go_list) do
                        local parent_str = ""
                        if go.parent_goid >= 0 and go.parent_goid ~= 65535 then
                            local p = go_by_id[go.parent_goid]
                            parent_str = string.format(" parent=%d(%s)j%d",
                                go.parent_goid, p and p.proto or "?", go.parent_joint)
                        end

                        local cli_str = ""
                        if #go.clients > 0 then
                            cli_str = " [" .. table.concat(go.clients, ",") .. "]"
                        end

                        local skel_str = ""
                        if go.num_joints > 0 then
                            skel_str = string.format(" jnt=%d", go.num_joints)
                        end

                        log.info(SYS, string.format(
                            "    %4d %-3s 0x%08X %-24s (%.0f,%.0f,%.0f)%s%s%s",
                            go.id, go.type, go.addr, go.proto,
                            go.px, go.py, go.pz,
                            skel_str, parent_str, cli_str))
                    end

                    total_count = total_count + #go_list
                end
            end
        end
    end

    log.info(SYS, string.format("\n  Total: %d game objects across %d contexts", total_count, arr_count))
end

log.info(SYS, "object/WAD dump loaded")
