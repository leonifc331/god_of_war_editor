-- GOW1 OSD Overlay
-- =====================================================================
-- Displays live game state and camera info on screen.

local SYS = "OSD"

local read_cstring     = gow1.util.read_cstring
local safe_read32      = gow1.util.safe_read32
local is_valid_ee_addr = gow1.util.is_valid_ee_addr
local CAM_MODE_NAMES   = gow1.cam.MODE_NAMES
local CAM_CTRL_NAMES   = gow1.cam.CTRL_NAMES

local GAME_STATE_NAMES = {
    [0]  = "Init",          [1]  = "LoadingShell",   [2]  = "BootScreen",
    [3]  = "Shell",         [4]  = "NewGame",        [5]  = "ShellLoad",
    [6]  = "ShellLoadDone", [7]  = "LoadCancelled",  [8]  = "LoadingHero",
    [9]  = "LoadingLevel",  [10] = "LoadChecking",   [11] = "Playing",
    [12] = "PauseMenu",     [13] = "PSMMenu",        [14] = "FailedOrDead",
    [15] = "SaveMenu",      [16] = "State16",        [17] = "SaveMemCard",
    [18] = "SaveMenuDone",
}

local MAX_ACTIVE_CAMS = 8
local EMPTY_CAM_LINE  = string.rep(" ", 36)

local prev_state     = -1
local prev_state_num = -1

----------------------------------------------------------------------
-- OSD blocks
----------------------------------------------------------------------
local blk_state  = osd.create_block("GOW1 State", "right", "top")
local blk_camera = osd.create_block("Camera",     "left",  "top")

----------------------------------------------------------------------
-- Read loaded level WAD names from WadServer contexts
----------------------------------------------------------------------
local function get_level_wad_names()
    local reg_ptr = gow1.server.get_svr_registered()
    local wad_svr = safe_read32(reg_ptr + 27 * 4)
    if wad_svr == 0 then return {} end

    local client_arrays = safe_read32(wad_svr + 0x24)
    local active_slot   = safe_read32(wad_svr + 0x44)
    if client_arrays == 0 or not is_valid_ee_addr(client_arrays) or active_slot >= 8 then return {} end

    local slot_base = client_arrays + active_slot * 0xC
    local arr_ptr   = safe_read32(slot_base)
    local arr_count = safe_read32(slot_base + 4)
    if arr_count == 0 or arr_count >= 64 or arr_ptr == 0 or not is_valid_ee_addr(arr_ptr) then return {} end

    local names = {}
    for j = 0, arr_count - 1 do
        local ctx = safe_read32(arr_ptr + j * 4)
        if ctx ~= 0 and is_valid_ee_addr(ctx) then
            local hp = safe_read32(ctx + 0x74)
            if hp ~= 0 and is_valid_ee_addr(hp) then
                local ok, n = pcall(read_cstring, hp + 0x28, 15)
                if ok and n:sub(1,4) == "WAD_" and not n:find("^WAD_R_") then
                    names[#names + 1] = n:sub(5)
                end
            end
        end
    end
    return names
end

----------------------------------------------------------------------
-- Camera mode override
----------------------------------------------------------------------
local cam_mode_override = nil
local cam_mode_saved    = nil

local function set_cam_mode(mode)
    local cam = safe_read32(gow1.addr.GCAMERA)
    if cam == 0 then return end
    if cam_mode_override == nil then
        cam_mode_saved = mem.read16(cam + 4)
    end
    mem.write16(cam + 4, mode)
    cam_mode_override = mode
    log.info(SYS, string.format("Camera mode -> %s (%d)",
        CAM_MODE_NAMES[mode] or "?", mode))
end

local function restore_cam_mode()
    if cam_mode_saved ~= nil then
        local cam = safe_read32(gow1.addr.GCAMERA)
        if cam ~= 0 then
            mem.write16(cam + 4, cam_mode_saved)
            log.info(SYS, string.format("Camera mode restored -> %s (%d)",
                CAM_MODE_NAMES[cam_mode_saved] or "?", cam_mode_saved))
        end
    end
    cam_mode_override = nil
    cam_mode_saved = nil
end

----------------------------------------------------------------------
-- Per-frame update
----------------------------------------------------------------------
local function update_osd()
    -- == Block 1: Game State ==
    local ok1, err1 = pcall(function()
        osd.begin(blk_state)

        local state = gow1.game.state()
        local state_name = GAME_STATE_NAMES[state] or string.format("Unknown", state)

        if state ~= prev_state_num then
            prev_state = prev_state_num
            prev_state_num = state
        end

        local loading = gow1.game.is_loading()

        osd.text(string.format("State: %s (%d)", state_name, state))
        if prev_state >= 0 then
            local prev_name = GAME_STATE_NAMES[prev_state] or string.format("Unknown", prev_state)
            osd.text(string.format("Prev:  %s (%d)", prev_name, prev_state), {color = "gray"})
        else
            osd.text(" ")
        end

        local level_wads = get_level_wad_names()
        if #level_wads > 0 then
            osd.text("Levels: " .. table.concat(level_wads, ", "))
        else
            osd.text(" ")
        end

        if loading then
            osd.text("LOADING...", {color = "yellow"})
        end

        osd.finish(blk_state)
    end)
    if not ok1 then
        osd.begin(blk_state)
        osd.text("Error: " .. tostring(err1), {color = "red"})
        osd.finish(blk_state)
    end

    -- == Block 2: Camera (fixed size) ==
    local ok2, err2 = pcall(function()
        osd.begin(blk_camera)

        local cam = safe_read32(gow1.addr.GCAMERA)
        if cam == 0 then
            osd.text("No camera", {color = "gray"})
            osd.text(" ")
            osd.text(" ")
            osd.text(" ")
            osd.separator()
            osd.text(" ")
            for i = 1, MAX_ACTIVE_CAMS do osd.text(EMPTY_CAM_LINE) end
            osd.finish(blk_camera)
            return
        end

        local mode = mem.read16(cam + 4)
        local mode_name = CAM_MODE_NAMES[mode] or string.format("Mode%d", mode)
        local zones_en = safe_read32(gow1.addr.ZONES_ENABLED) ~= 0
        local override_str = cam_mode_override and " [override]" or ""

        local world_idle = mem.read32(gow1.addr.WORLD_IDLE) ~= 0
        osd.text(string.format("%s%s%s%s", mode_name,
            zones_en and " [zones]" or "",
            override_str,
            world_idle and " [idle]" or ""),
            {color = cam_mode_override and "yellow" or "green"})

        osd.separator()

        local ok_cn, cur_name  = pcall(read_cstring, cam + 0x808, 24)
        local ok_pn, prev_name = pcall(read_cstring, cam + 0x820, 24)
        if not ok_cn then cur_name = "" end
        if not ok_pn then prev_name = "" end
        osd.text(cur_name ~= "" and string.format("Cur: %s", cur_name) or " ")
        osd.text((prev_name ~= "" and prev_name ~= cur_name)
            and string.format("Prev: %s", prev_name) or " ",
            {color = "gray"})

        local cli_go = safe_read32(cam + 0x8)
        if cli_go ~= 0 and is_valid_ee_addr(cli_go) then
            local px = mem.read_float(cli_go + 0x50)
            local py = mem.read_float(cli_go + 0x54)
            local pz = mem.read_float(cli_go + 0x58)
            osd.text(string.format("Pos: %.0f, %.0f, %.0f", px, py, pz))
        else
            osd.text(" ")
        end

        local count = safe_read32(cam + 0x838)
        local shown = 0

        osd.separator()
        if count > 0 and count <= 20 then
            osd.text(string.format("Active: %d", count), {color = "cyan"})
            for i = 0, math.min(count - 1, MAX_ACTIVE_CAMS - 1) do
                local cli_ptr = safe_read32(cam + 0x83c + i * 4)
                local cd = gow1.cam.read_data(cli_ptr)
                if cd then
                    local ctrl = string.format("%s/%s",
                        CAM_CTRL_NAMES[cd.mode_a] or "?",
                        CAM_CTRL_NAMES[cd.mode_b] or "?")
                    local mark = (cd.rcm == cur_name) and "> " or "  "
                    osd.text(string.format("%s%-16s p=%-3d %s", mark, cd.rcm, cd.priority, ctrl),
                        {color = (cd.rcm == cur_name) and "white" or "gray"})
                    shown = shown + 1
                end
            end
        else
            osd.text(" ")
        end
        for i = shown + 1, MAX_ACTIVE_CAMS do
            osd.text(EMPTY_CAM_LINE)
        end

        osd.finish(blk_camera)
    end)
    if not ok2 then
        osd.begin(blk_camera)
        osd.text("Error: " .. tostring(err2), {color = "red"})
        osd.finish(blk_camera)
    end
end

----------------------------------------------------------------------
-- Per-frame hook: OSD update + mode enforcement
----------------------------------------------------------------------
cpu.hook(gow1.addr.GAME_FRAME, function()
    if gow1.dma.frame_tick then gow1.dma.frame_tick() end

    if cam_mode_override then
        local cam = safe_read32(gow1.addr.GCAMERA)
        if cam ~= 0 then
            mem.write16(cam + 4, cam_mode_override)
        end
    end
    update_osd()
end)

----------------------------------------------------------------------
-- UI commands
----------------------------------------------------------------------
ui.set_group("GOW1 Camera", "Camera mode controls")

local cam_mode_options = {}
for i = 0, 5 do
    cam_mode_options[#cam_mode_options + 1] = string.format("%d: %s", i, CAM_MODE_NAMES[i] or "?")
end
local cam_mode_select = ui.widget_checkbox("cam_mode_select", {
    label="Camera Mode", options=cam_mode_options, dropdown=true
})
cam_mode_select:on_change(function(val)
    local mode = tonumber(val:match("^(%d+):"))
    if mode then set_cam_mode(mode) end
end)

ui.widget_button("cam_restore", {label="Restore Camera", callback=function()
    restore_cam_mode()
end})

log.info(SYS, "OSD overlay loaded")
