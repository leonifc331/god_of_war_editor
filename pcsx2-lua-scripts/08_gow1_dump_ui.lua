-- GOW1 Dump UI widgets and save-to-file
-- =====================================================================
-- Populates: gow1.dump.save + registers all dump UI commands

local SYS = "Dump"

----------------------------------------------------------------------
-- Save to file
----------------------------------------------------------------------
function gow1.dump.save(path)
    path = path or "/tmp/gow1_dump.txt"
    local f = io.open(path, "w")
    if not f then log.error(SYS, "Cannot open " .. path); return end
    local level = gow1.game.level_name and gow1.game.level_name() or "?"
    f:write(string.format("GOW1 Dump - Level: %s\n", level))
    f:write(string.rep("=", 80) .. "\n\n")

    -- Resources by WAD
    local wad_names = {}
    for wn in pairs(gow1.res.wad_resources) do wad_names[#wad_names + 1] = wn end
    table.sort(wad_names)
    f:write(string.format("Resources (%d WADs, %d total)\n", #wad_names, gow1.res.capture_count))
    f:write(string.rep("-", 80) .. "\n")
    for _, wn in ipairs(wad_names) do
        local resources = gow1.res.wad_resources[wn]
        table.sort(resources, function(a, b) return a.name < b.name end)
        f:write(string.format("\n--- %s (%d resources) ---\n", wn, #resources))
        for _, r in ipairs(resources) do
            f:write(string.format("  %-32s  0x%08X  0x%s\n", r.name, r.value, r.checksum))
        end
    end

    -- DMA chain
    if gow1.dma.last_addr ~= 0 then
        f:write(string.format("\n\nDMA Chain (kick #%d, ch=%d)\n", gow1.dma.kick_count, gow1.dma.last_channel))
        f:write(string.rep("-", 80) .. "\n")
        local ok, tags, total_qwc = pcall(gow1.dma.walk_chain, gow1.dma.last_addr)
        if ok then
            f:write(gow1.dma.format_chain(tags, total_qwc, gow1.dma.last_addr, true, false) .. "\n")
        end
    end

    f:close()
    log.info(SYS, "Saved to " .. path)
end

----------------------------------------------------------------------
-- UI commands
----------------------------------------------------------------------
ui.set_group("GOW1 Dump", "Game object, WAD, and DMA dumps")

ui.widget_button("dump_cameras",      {label="Dump Cameras",      callback=function() gow1.dump.cameras() end})
ui.widget_button("dump_game_objects", {label="Dump Game Objects", callback=function() gow1.dump.game_objects() end})
ui.widget_button("dump_wad_tree",     {label="Dump WAD Tree",     callback=function() gow1.dump.wad_tree() end})
ui.widget_button("dump_twk",          {label="Dump TWK Tree",     callback=function() gow1.dump.twk_tree() end})
ui.widget_button("dump_dma_frame",    {label="Dump DMA Frame",    callback=function() gow1.dma.frame_arm() end})

local dma_file_input = ui.widget_text("dump_dma_path", {label="DMA File", default="/tmp/gow1_dma_frame.txt"})
ui.widget_button("dump_dma_to_file", {label="Dump DMA to File", callback=function()
    local path = dma_file_input:get()
    gow1.dma.frame_arm(path ~= "" and path or "/tmp/gow1_dma_frame.txt")
end})

local dma_addr_input = ui.widget_text("dump_dma_addr", {label="DMA Address", default=""})
ui.widget_button("dump_dma_at", {label="Dump DMA at Addr", callback=function()
    local a = dma_addr_input:get()
    if a ~= "" then gow1.dma.dump_at(a, true) end
end})

local save_path_input = ui.widget_text("dump_save_path", {label="Save Path", default=""})
ui.widget_button("dump_save", {label="Save Dump", callback=function()
    local path = save_path_input:get()
    gow1.dump.save(path ~= "" and path or nil)
end})

log.info(SYS, "dump UI loaded")
