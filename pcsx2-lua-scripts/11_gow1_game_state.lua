-- GOW1 game state helpers and level loading
-- =====================================================================
-- Populates: gow1.game.state, gow1.game.level_name, gow1.game.is_loading,
--            gow1.game.load_level

ui.set_group("GOW1 Level")

local GAME_STATE_ADDR  = 0x0029e560
local LEVEL_NAME_ADDR  = 0x0029e550
local LOADING_ADDR     = 0x0029e56c
local BONUS_LEVEL_ADDR = 0x0029e5e8

function gow1.game.state() return mem.read32(GAME_STATE_ADDR) end
function gow1.game.level_name() return mem.read_string(LEVEL_NAME_ADDR, 8) end
function gow1.game.is_loading() return mem.read32(LOADING_ADDR) ~= 0 end

----------------------------------------------------------------------
-- Recent levels persistence
----------------------------------------------------------------------
local MAX_RECENT_LEVELS = 3
local RECENT_LEVELS_KEY = "recent_levels_" .. emu.game_serial()

local function load_recent_levels()
    local raw = config.get(RECENT_LEVELS_KEY, "")
    if raw == "" then return {} end
    local list = {}
    for name in raw:gmatch("[^,]+") do
        list[#list + 1] = name
    end
    return list
end

local function save_recent_levels(list)
    config.set(RECENT_LEVELS_KEY, table.concat(list, ","))
end

local function push_recent_level(name)
    local list = load_recent_levels()
    for i = #list, 1, -1 do
        if list[i] == name then table.remove(list, i) end
    end
    table.insert(list, 1, name)
    while #list > MAX_RECENT_LEVELS do table.remove(list) end
    save_recent_levels(list)
end

----------------------------------------------------------------------
-- Level loading
----------------------------------------------------------------------
function gow1.game.load_level(name)
    local state = gow1.game.state()
    if state ~= 3 then
        log.warn("GOW1", "[LEVEL] Cannot load -- not in main menu (state=" .. state .. ")")
        return
    end
    for i = 0, 7 do mem.write8(LEVEL_NAME_ADDR + i, 0) end
    local n = math.min(#name, 7)
    for i = 1, n do
        mem.write8(LEVEL_NAME_ADDR + i - 1, string.byte(name, i))
    end
    mem.write32(BONUS_LEVEL_ADDR, LEVEL_NAME_ADDR)
    push_recent_level(name)
    log.info("GOW1", "[LEVEL] Loading: " .. name)
end

----------------------------------------------------------------------
-- UI widgets
----------------------------------------------------------------------
local last_level = ""
local recent = load_recent_levels()
if #recent > 0 then last_level = recent[1] end

local level_input = ui.widget_text("load_level_name", {label="Level Name", default=last_level})
level_input:on_submit(function()
    local name = level_input:get()
    if name ~= "" then gow1.game.load_level(name) end
end)

ui.widget_button("load_level", {label="Load Level", callback=function()
    local name = level_input:get()
    if name ~= "" then gow1.game.load_level(name) end
end})

if #recent > 0 then
    local level_list = ui.widget_checkbox("recent_levels", {
        label="Recent Levels", options=recent, list=true
    })
    level_list:on_change(function(val)
        level_input:set(val)
    end)
    level_list:on_submit(function()
        local name = level_list:get()
        if name ~= "" then gow1.game.load_level(name) end
    end)
end

log.info("GOW1", "game state + level loading ready")
