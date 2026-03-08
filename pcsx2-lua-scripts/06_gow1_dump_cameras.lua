-- GOW1 Camera data reading and dump
-- =====================================================================
-- Populates: gow1.cam.MODE_NAMES, gow1.cam.CTRL_NAMES,
--            gow1.cam.read_data, gow1.dump.cameras

local SYS = "Dump"
local read_cstring     = gow1.util.read_cstring
local safe_read32      = gow1.util.safe_read32
local is_valid_ee_addr = gow1.util.is_valid_ee_addr
local EE_RAM_MAX       = gow1.addr.EE_RAM_MAX

----------------------------------------------------------------------
-- Camera constants
----------------------------------------------------------------------
gow1.cam.MODE_NAMES = {
    [0] = "Fixed", [1] = "Zoned", [2] = "ModelViewer",
    [3] = "Flying", [4] = "Freeze", [5] = "Ballista",
}

gow1.cam.CTRL_NAMES = {
    [0] = "Zoom", [1] = "Tilt", [2] = "Combo", [3] = "Fixed",
}

----------------------------------------------------------------------
-- Read camera client data
----------------------------------------------------------------------
function gow1.cam.read_data(cli_ptr)
    if cli_ptr == 0 or not is_valid_ee_addr(cli_ptr) then return nil end
    local data = safe_read32(cli_ptr + 0x1C)
    if data == 0 or not is_valid_ee_addr(data) then return nil end

    local mode_a = mem.read16(data + 0x18)
    local mode_b = mem.read16(data + 0x1A)
    local fov    = mem.read_float(data + 0x1C)
    local dist_min = mem.read_float(data + 0x20)
    local dist_max = mem.read_float(data + 0x24)
    local height   = mem.read_float(data + 0x28)
    local far_clip = mem.read_float(data + 0x30)
    local flags    = safe_read32(data + 0x14)
    local priority = safe_read32(data + 0x5C)
    local zn_count = safe_read32(data + 0x6C)

    local ok1, rcm_name = pcall(read_cstring, data + 0x78, 24)
    if not ok1 then rcm_name = "" end
    local ok2, ncv_name = pcall(read_cstring, data + 0x90, 24)
    if not ok2 then ncv_name = "" end

    local zones = {}
    if zn_count > 0 and zn_count < 32 then
        local zn_ptr = safe_read32(data + 0x70)
        if zn_ptr ~= 0 and is_valid_ee_addr(zn_ptr) then
            for z = 0, math.min(zn_count - 1, 7) do
                local ok3, zname = pcall(read_cstring, zn_ptr + z * 0x20, 20)
                if ok3 and zname ~= "" then zones[#zones+1] = zname end
            end
        end
    end

    return {
        cli = cli_ptr, data = data,
        rcm = rcm_name, ncv = ncv_name,
        mode_a = mode_a, mode_b = mode_b,
        fov = fov, dist_min = dist_min, dist_max = dist_max,
        height = height, far_clip = far_clip,
        flags = flags, priority = priority,
        zones = zones,
    }
end

----------------------------------------------------------------------
-- Camera dump
----------------------------------------------------------------------
function gow1.dump.cameras()
    local cam = safe_read32(gow1.addr.GCAMERA)
    if cam == 0 then log.warn(SYS, "gCamera is NULL"); return end

    local CAM_MODE_NAMES = gow1.cam.MODE_NAMES
    local CAM_CTRL_NAMES = gow1.cam.CTRL_NAMES

    local mode     = mem.read16(cam + 4)
    local sub_mode = mem.read16(cam + 6)
    local ok1, cur_name  = pcall(mem.read_string, cam + 0x808, 24)
    if not ok1 then cur_name = "?" end
    local ok2, prev_name = pcall(mem.read_string, cam + 0x820, 24)
    if not ok2 then prev_name = "?" end
    local zones_en  = safe_read32(gow1.addr.ZONES_ENABLED)
    local submitted = safe_read32(gow1.addr.SUBMITTED_COUNT)

    local cli_go = safe_read32(cam + 0x8)
    local px, py, pz = 0, 0, 0
    if cli_go ~= 0 and is_valid_ee_addr(cli_go) then
        px = mem.read_float(cli_go + 0x50)
        py = mem.read_float(cli_go + 0x54)
        pz = mem.read_float(cli_go + 0x58)
    end

    log.info(SYS, string.format("=== Camera State (gCamera @ 0x%08X) ===", cam))
    log.info(SYS, string.format("  Mode: %d (%s)  sub=%d  zones=%s",
        mode, CAM_MODE_NAMES[mode] or "?", sub_mode, zones_en ~= 0 and "on" or "off"))
    log.info(SYS, string.format("  Current: '%s'  Previous: '%s'", cur_name, prev_name))
    log.info(SYS, string.format("  Position: (%.1f, %.1f, %.1f)  submitted=%d", px, py, pz, submitted))

    local count = safe_read32(cam + 0x838)
    log.info(SYS, string.format("\n  --- Active Cameras (%d) ---", count))

    for i = 0, math.min(count - 1, 20) do
        local cli_ptr = safe_read32(cam + 0x83c + i * 4)
        local cd = gow1.cam.read_data(cli_ptr)
        if cd then
            local mode_str = string.format("%s/%s",
                CAM_CTRL_NAMES[cd.mode_a] or string.format("m%d", cd.mode_a),
                CAM_CTRL_NAMES[cd.mode_b] or string.format("m%d", cd.mode_b))
            local zone_str = #cd.zones > 0 and (" zones={" .. table.concat(cd.zones, ", ") .. "}") or ""
            local ncv_str = cd.ncv ~= "" and (" ncv=" .. cd.ncv) or ""
            log.info(SYS, string.format(
                "    [%d] 0x%08X %-20s pri=%-3d %s  fov=%.1f dist=%.0f/%.0f h=%.0f%s%s",
                i, cd.cli, cd.rcm, cd.priority, mode_str,
                cd.fov, cd.dist_min, cd.dist_max, cd.height,
                ncv_str, zone_str))
        end
    end

    -- All cameras from CameraServer client pools
    local reg_ptr = gow1.server.get_svr_registered()
    local cam_svr = safe_read32(reg_ptr + 9 * 4)
    if cam_svr ~= 0 then
        local client_arrays = safe_read32(cam_svr + 0x24)
        local active_slot   = safe_read32(cam_svr + 0x44)
        local slot_base = client_arrays + active_slot * 0xC
        local arr_ptr   = safe_read32(slot_base)
        local ctx_count = safe_read32(slot_base + 4)

        local active_set = {}
        for i = 0, math.min(count - 1, 20) do
            local p = safe_read32(cam + 0x83c + i * 4)
            if p ~= 0 then active_set[p] = true end
        end

        local pools_seen = {}
        local all_cameras = {}

        local function scan_camera_pool(pool_addr)
            if pools_seen[pool_addr] then return end
            pools_seen[pool_addr] = true

            local elem_size = safe_read32(pool_addr + 8)
            local align = mem.read16(pool_addr + 0xC)
            local grow_count = mem.read16(pool_addr + 0xE)
            if elem_size ~= 288 then return end
            if align == 0 then align = 4 end

            local free_set = {}
            local fp = safe_read32(pool_addr + 0x10)
            local fc = 0
            while fp ~= 0 and is_valid_ee_addr(fp) and fc < 500 do
                free_set[fp] = true
                fp = safe_read32(fp)
                fc = fc + 1
            end

            local function check_elem(elem)
                if free_set[elem] then return end
                local d = safe_read32(elem + 0x1C)
                if d == 0 or not is_valid_ee_addr(d) then return end
                local cd = gow1.cam.read_data(elem)
                if cd and cd.rcm ~= "" and cd.rcm:sub(1,4) == "RCM_" and cd.rcm ~= "RCM_NULL" then
                    cd.is_active = active_set[elem] or false
                    all_cameras[#all_cameras+1] = cd
                end
            end

            local ds = pool_addr + 0x18
            ds = ds + (align - ds % align) % align
            for i = 0, 8 do check_elem(ds + i * elem_size) end

            local chain = safe_read32(pool_addr + 0x14)
            while chain ~= 0 and is_valid_ee_addr(chain) do
                local bd = chain + 4
                bd = bd + (align - bd % align) % align
                for i = 0, grow_count - 1 do check_elem(bd + i * elem_size) end
                chain = safe_read32(chain)
            end
        end

        for c = 1, math.min(ctx_count - 1, 30) do
            local ctx_ptr = safe_read32(arr_ptr + c * 4)
            if ctx_ptr ~= 0 and is_valid_ee_addr(ctx_ptr) then
                local pool_ptr = safe_read32(ctx_ptr + 0x48)
                if pool_ptr ~= 0 and is_valid_ee_addr(pool_ptr) then
                    pcall(scan_camera_pool, pool_ptr)
                end
            end
        end

        table.sort(all_cameras, function(a, b) return a.rcm < b.rcm end)

        local pool_count = 0
        for _ in pairs(pools_seen) do pool_count = pool_count + 1 end

        log.info(SYS, string.format(
            "\n  --- All Cameras (%d from %d pools) ---", #all_cameras, pool_count))

        for _, cd in ipairs(all_cameras) do
            local act = cd.is_active and "*" or " "
            local mode_str = string.format("%s/%s",
                CAM_CTRL_NAMES[cd.mode_a] or string.format("m%d", cd.mode_a),
                CAM_CTRL_NAMES[cd.mode_b] or string.format("m%d", cd.mode_b))
            local zone_str = #cd.zones > 0 and (" zones={" .. table.concat(cd.zones, ", ") .. "}") or ""
            local ncv_str = cd.ncv ~= "" and (" ncv=" .. cd.ncv) or ""
            log.info(SYS, string.format(
                "   %s %-24s pri=%-3d %s%s%s",
                act, cd.rcm, cd.priority, mode_str, ncv_str, zone_str))
        end

        log.info(SYS, string.format("\n  Total: %d cameras", #all_cameras))
    end
end

log.info(SYS, "camera dump loaded")
