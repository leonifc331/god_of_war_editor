-- GOW1 Core: Namespace, helpers, resource/hash/TWK/animation/DMA hooks
-- =====================================================================
-- Provides the gow1.* namespace used by all other scripts.
-- Hooks stdDynaStringDB::Add, IFF processing, renderer constructors,
-- hash functions, dc tree ops, animation system, and dma::Kick.
--
-- Addresses (GOW1 NTSC SCUS_97399):

----------------------------------------------------------------------
-- Namespace
----------------------------------------------------------------------
gow1 = gow1 or {}
gow1.util   = gow1.util   or {}
gow1.addr   = gow1.addr   or {}
gow1.server = gow1.server or {}
gow1.rbtree = gow1.rbtree or {}
gow1.hash   = gow1.hash   or {}
gow1.res    = gow1.res    or {}
gow1.dma    = gow1.dma    or {}
gow1.twk    = gow1.twk    or {}
gow1.cam    = gow1.cam    or {}   -- populated by 06_gow1_dump_cameras.lua
gow1.game   = gow1.game   or {}   -- populated by 11_gow1_game_state.lua
gow1.dump   = gow1.dump   or {}   -- populated by dump scripts

----------------------------------------------------------------------
-- Address constants (consolidated, no duplication across scripts)
----------------------------------------------------------------------
local addr = gow1.addr

-- Resource hooks
addr.DYNASTRINGDB_ADD   = 0x00175b38
addr.IFF_PROCESS        = 0x001789e0
addr.IFF_LOADCLIENT_RET = 0x00178a60
addr.REN_MATERIAL_CTOR  = 0x00153728
addr.REN_MATSTAGE_ALLOC = 0x00153804
addr.REN_TEXTURE_CTOR   = 0x001664c0
addr.REN_GFXCLUT_CTOR   = 0x0014c4e8
addr.REN_GFXCLUT_GIFBUF = 0x0014c734

-- Hash function hooks
addr.GENERATE_CHECKSUM       = 0x00175740
addr.GENERATE_CHECKSUM_UPPER = 0x00175780

-- TWK hooks
addr.TWK_STRING_TABLE   = 0x0017eb40
addr.TWK_SYMBOL_TABLE   = 0x0017ead0
addr.DC_ADD_CHILD       = 0x0017f448
addr.DC_INIT_NODE_NEW   = 0x00180a48

-- Animation hooks
addr.ANM_CREATE_LIST     = 0x00100ea8
addr.ANM_POOL_ALLOC      = 0x00100db8
addr.ANM_POOL_ALLOC_RET  = 0x00100e20

-- DMA hooks
addr.DMA_KICK           = 0x0013f730
addr.DMA_FIRSTLOC       = 0x0033101c

-- Global data
addr.STACK_BASE_PTR     = 0x002fd8d8
addr.STACK_INDEX        = 0x002fd8dc
addr.POOL_BASE          = 0x0029c4bc
addr.NIL_PTR            = 0x0029c4b4
addr.SVR_REGISTERED     = 0x0032e848
addr.WAD_DEPTH          = 0x002fddc0
addr.WAD_STACK          = 0x002fdd80
addr.ROOT_DYNASTRING    = 0x00304a64
addr.RESOURCE_MAP       = 0x0032ec58

-- Camera
addr.GCAMERA            = 0x0029e2a4
addr.SUBMITTED_COUNT    = 0x0029e26c
addr.ZONES_ENABLED      = 0x0029e270
addr.WORLD_IDLE         = 0x0029ccb4

-- dc VFS
addr.DC_ROOT            = 0x0029c740
addr.DC_VFS_HEAP        = 0x0032ec4c

-- Entity
addr.ENTITY_INFO        = 0x00244960

-- Game frame
addr.GAME_FRAME         = 0x0017a9e8

-- Memory
addr.EE_RAM_MAX         = 0x02000000

local EE_RAM_MAX = addr.EE_RAM_MAX
local HASH_DICT_PATH = "/home/mogaika/projects/github/mogaika/god_of_war_browser/strings.dump.txt"

----------------------------------------------------------------------
-- Server names
----------------------------------------------------------------------
gow1.server.NAMES = {
    [0]="padding0",     [1]="GOServer",       [2]="renPrimMaster",
    [3]="AnimServer",   [4]="ScriptServer",   [5]="Master_Server",
    [6]="LightServer",  [7]="TextureServer",  [8]="MatServer",
    [9]="CameraServer", [10]="ProServer",     [11]="EpiServer",
    [12]="GfxClutSvr",  [13]="renMasterSvr",  [14]="renTriStripSvr",
    [15]="renModelSvr", [16]="padding16",     [17]="CollisionSvr",
    [18]="padding18",   [19]="ParticleSvr",   [20]="WaypointSvr",
    [21]="EvtServer",   [22]="padding22",     [23]="BhvrServer",
    [24]="SoundServer", [25]="padding25",     [26]="EmitterSvr",
    [27]="WadServer",   [28]="renEEPrimSvr",  [29]="renSTriStripSvr",
    [30]="EffectsSvr",  [31]="padding31",     [32]="renPtclPrimSvr",
    [33]="renFlashSvr", [34]="renFlashPrimSvr",[35]="renLineSvr",
    [36]="renLStripSvr",[37]="padding37",     [38]="padding38",
    [39]="renShadowSvr",
}

function gow1.server.get_svr_registered() return addr.SVR_REGISTERED end

----------------------------------------------------------------------
-- Utility helpers
----------------------------------------------------------------------
function gow1.util.read_cstring(a, max_len)
    max_len = max_len or 48
    if a == 0 then return "" end
    local chars = {}
    for i = 0, max_len - 1 do
        local b = mem.read8(a + i)
        if b == 0 then break end
        chars[#chars + 1] = (b >= 32 and b < 127) and string.char(b) or "?"
    end
    return table.concat(chars)
end

function gow1.util.is_valid_ee_addr(a)
    return a ~= 0 and (a & 0x3) == 0 and a < EE_RAM_MAX
end

function gow1.util.safe_read32(a)
    if not gow1.util.is_valid_ee_addr(a) then return 0 end
    local ok, v = pcall(mem.read32, a)
    return ok and v or 0
end

local function safe_tag(a, key, value)
    if a == 0 then return end
    mem.zone_tag(a, key, value)
    gow1.res.tag_count = gow1.res.tag_count + 1
end

-- Local aliases for internal use
local read_cstring     = gow1.util.read_cstring
local is_valid_ee_addr = gow1.util.is_valid_ee_addr
local safe_read32      = gow1.util.safe_read32

----------------------------------------------------------------------
-- RBTree traversal (for stdDynaStringDB)
----------------------------------------------------------------------
function gow1.rbtree.traverse(root_ptr, pool_base, nil_addr, callback)
    local stack = {}
    local current = root_ptr
    local count = 0
    while (current ~= nil_addr and current ~= 0) or #stack > 0 do
        while current ~= nil_addr and current ~= 0 do
            stack[#stack + 1] = current
            current = pool_base + mem.read16(current + 0xA) * 16
        end
        if #stack == 0 then break end
        current = stack[#stack]; stack[#stack] = nil
        callback(mem.read32(current), mem.read32(current + 4) & 0x7FFFFFFF)
        count = count + 1
        if count >= 10000 then break end
        current = pool_base + mem.read16(current + 0xC) * 16
    end
    return count
end

function gow1.rbtree.get_globals()
    return mem.read32(addr.POOL_BASE), mem.read32(addr.NIL_PTR)
end

function gow1.rbtree.get_global_dynastring()
    local base = mem.read32(addr.STACK_BASE_PTR)
    local idx  = mem.read32(addr.STACK_INDEX)
    return mem.read32(base + idx * 4)
end

----------------------------------------------------------------------
-- Resource state
----------------------------------------------------------------------
gow1.res.captured      = {}   -- checksum_hex -> {name, value, db, wad}
gow1.res.capture_count = 0
gow1.res.wad_resources = {}   -- wad_name -> list of {name, value, checksum}
gow1.res.tag_count     = 0
local _last_gfxclut_name = ""

local function get_current_wad_name()
    local depth = mem.read32(addr.WAD_DEPTH)
    if depth == 0 then return "global" end
    local ctx_ptr = mem.read32(addr.WAD_STACK + depth * 4)
    if ctx_ptr == 0 then return "global" end
    local heap_zone = mem.read32(ctx_ptr + 0x0C)
    if heap_zone == 0 then return "global" end
    local name = read_cstring(heap_zone + 0x28, 15)
    return name ~= "" and name or "global"
end

local function add_to_wad(wad_name, res_name, value, checksum_hex)
    if not gow1.res.wad_resources[wad_name] then
        gow1.res.wad_resources[wad_name] = {}
    end
    local t = gow1.res.wad_resources[wad_name]
    t[#t + 1] = {name = res_name, value = value, checksum = checksum_hex}
end

----------------------------------------------------------------------
-- Hash tracker
----------------------------------------------------------------------
gow1.hash.names = {}   -- hash (u32) -> string
gow1.hash.count = 0

function gow1.hash.checksum(str, init)
    local h = init or 0
    for i = 1, #str do
        h = (h * 0x7F + str:byte(i)) & 0xFFFFFFFF
    end
    return h
end

function gow1.hash.checksum_upper(str, init)
    local h = init or 0
    for i = 1, #str do
        local c = str:byte(i)
        if c >= 0x61 and c <= 0x7A then c = c - 0x20 end
        h = (h * 0x7F + c) & 0xFFFFFFFF
    end
    return h
end

function gow1.hash.lookup(hash)
    return gow1.hash.names[hash]
end

local function load_hash_dict(path)
    local f = io.open(path, "r")
    if not f then return 0 end
    local count = 0
    local names = gow1.hash.names
    local checksum = gow1.hash.checksum
    local checksum_upper = gow1.hash.checksum_upper
    for line in f:lines() do
        if line ~= "" then
            local h_cs = checksum(line)
            local h_uc = checksum_upper(line)
            if not names[h_cs] then names[h_cs] = line; count = count + 1 end
            if h_uc ~= h_cs and not names[h_uc] then names[h_uc] = line; count = count + 1 end
        end
    end
    f:close()
    return count
end

local dict_loaded = load_hash_dict(HASH_DICT_PATH)
if dict_loaded > 0 then
    gow1.hash.count = gow1.hash.count + dict_loaded
    log.info("GOW1", string.format("hash dict: %d entries from %s", dict_loaded, HASH_DICT_PATH))
end

----------------------------------------------------------------------
-- TWK state
----------------------------------------------------------------------
gow1.twk.resources = {}   -- track loaded TWK resources
gow1.twk.tag_count = 0

local DC_TYPE_NAMES = {
    [1] = "data", [3] = "dir", [4] = "data", [5] = "tmpl", [6] = "inst",
}

-- Build path string by walking parent pointers from a dc node up to root.
function gow1.twk.dc_build_path(node_addr)
    local parts = {}
    local a = node_addr
    local safety = 0
    local names = gow1.hash.names
    while a ~= 0 and is_valid_ee_addr(a) and safety < 64 do
        local hash = safe_read32(a)
        local name = names[hash]
        if not name then
            if hash == 0 or hash == 0xFFFFFFFF then
                name = ""  -- root node
            else
                name = string.format("0x%08X", hash)
            end
        end
        if name ~= "" then
            parts[#parts + 1] = name
        end
        a = safe_read32(a + 4)  -- parent ptr
        safety = safety + 1
    end
    local n = #parts
    for i = 1, n // 2 do
        parts[i], parts[n - i + 1] = parts[n - i + 1], parts[i]
    end
    return table.concat(parts, "/")
end

local DC_FIELD_DESCS = {
    [0x002BACF0] = "int32",   [0x002BAD68] = "int32v",  [0x002BADE0] = "index",
    [0x002BAE58] = "int16",   [0x002BAF48] = "int8",    [0x002BAC78] = "enum",
    [0x002C0290] = "u16",     [0x002C00B0] = "string",  [0x002C0128] = "bitfield",
    [0x002BAED0] = "go_ref",
}

----------------------------------------------------------------------
-- DMA state
----------------------------------------------------------------------
gow1.dma.kick_count     = 0
gow1.dma.last_kicks     = {}
gow1.dma.last_kicks_max = 8
gow1.dma.last_kicks_idx = 0
gow1.dma.last_addr      = 0
gow1.dma.last_channel   = 0
gow1.dma.kick_callback  = nil  -- set by dma capture script

----------------------------------------------------------------------
-- Resource hooks (always on)
----------------------------------------------------------------------
cpu.hook(addr.DYNASTRINGDB_ADD, function()
    pcall(function()
        local a1, a2 = reg.a1, reg.a2
        if a1 == 0 then return end
        local name = read_cstring(a1, 48)
        if name == "" then return end
        local csum = 0
        for i = 1, #name do
            csum = (csum * 0x7F + name:upper():byte(i)) & 0xFFFFFFFF
        end
        local hex = string.format("%08X", csum)
        local wad = get_current_wad_name()
        gow1.res.captured[hex] = {name = name, value = a2, db = reg.a0, wad = wad}
        gow1.res.capture_count = gow1.res.capture_count + 1
        add_to_wad(wad, name, a2, hex)
    end)
end)

cpu.hook(addr.IFF_PROCESS, function()
    pcall(function()
        local a0, a1 = reg.a0, reg.a1
        if a0 == 0 then return end
        local name = read_cstring(a0 + 8, 24)
        local svr_idx = mem.read16(a1)
        local svr_nm = gow1.server.NAMES[svr_idx] or "?"
        local wad = get_current_wad_name()
        -- log.info("ResDump", string.format("IFF svr=%2d(%-14s) '%s' [%s]", svr_idx, svr_nm, name, wad))
    end)
end)

cpu.hook(addr.IFF_LOADCLIENT_RET, function()
    pcall(function()
        local res_ptr = reg.v0
        if res_ptr == 0 then return end
        local name_addr, data_ptr = reg.s0 + 8, reg.s2
        if name_addr == 0 or data_ptr == 0 then return end
        local name = read_cstring(name_addr, 24)
        if name == "" then return end
        local svr_nm = gow1.server.NAMES[mem.read16(data_ptr)] or string.format("svr%d", mem.read16(data_ptr))
        safe_tag(res_ptr, "name", name)
        safe_tag(res_ptr, "server", svr_nm)
    end)
end)

cpu.hook(addr.REN_MATERIAL_CTOR, function()
    pcall(function()
        local obj_ptr, name_addr = reg.a0, reg.a2
        if obj_ptr == 0 or name_addr == 0 then return end
        local name = read_cstring(name_addr, 24)
        if name == "" then return end
        safe_tag(obj_ptr, "name", name)
        safe_tag(obj_ptr, "server", "MatServer")
    end)
end)

cpu.hook(addr.REN_MATSTAGE_ALLOC, function()
    pcall(function()
        local stage_ptr, name_addr = reg.v0, reg.a2
        if stage_ptr == 0 or name_addr == 0 then return end
        local name = read_cstring(name_addr, 24)
        if name == "" then return end
        safe_tag(stage_ptr, "name", string.format("%s#stage.%d", name, reg.s2))
        safe_tag(stage_ptr, "server", "MatServer")
    end)
end)

cpu.hook(addr.REN_TEXTURE_CTOR, function()
    pcall(function()
        local obj_ptr, name_addr = reg.a0, reg.a2
        if obj_ptr == 0 or name_addr == 0 then return end
        local name = read_cstring(name_addr, 24)
        if name == "" then return end
        safe_tag(obj_ptr, "name", name)
        safe_tag(obj_ptr, "server", "TextureServer")
    end)
end)

cpu.hook(addr.REN_GFXCLUT_CTOR, function()
    pcall(function()
        local obj_ptr, name_addr = reg.a0, reg.a2
        if obj_ptr == 0 or name_addr == 0 then return end
        local name = read_cstring(name_addr, 24)
        if name == "" then return end
        _last_gfxclut_name = name
        safe_tag(obj_ptr, "name", name)
        safe_tag(obj_ptr, "server", "GfxClutSvr")
    end)
end)

cpu.hook(addr.REN_GFXCLUT_GIFBUF, function()
    pcall(function()
        local buf_ptr = reg.a0
        if buf_ptr == 0 or _last_gfxclut_name == "" then return end
        safe_tag(buf_ptr, "name", _last_gfxclut_name .. "#gif")
        safe_tag(buf_ptr, "server", "GfxClutSvr")
    end)
end)

----------------------------------------------------------------------
-- Hash tracker hooks (always on)
----------------------------------------------------------------------
cpu.hook(addr.GENERATE_CHECKSUM, function()
    pcall(function()
        local str_addr = reg.a0
        if str_addr == 0 then return end
        if reg.a1 ~= 0 then return end
        local s = read_cstring(str_addr, 64)
        if s == "" then return end
        local h = gow1.hash.checksum(s)
        if not gow1.hash.names[h] then
            gow1.hash.names[h] = s
            gow1.hash.count = gow1.hash.count + 1
        end
    end)
end)

cpu.hook(addr.GENERATE_CHECKSUM_UPPER, function()
    pcall(function()
        local str_addr = reg.a0
        if str_addr == 0 then return end
        if reg.a1 ~= 0 then return end
        local s = read_cstring(str_addr, 64)
        if s == "" then return end
        local h = gow1.hash.checksum_upper(s)
        if not gow1.hash.names[h] then
            gow1.hash.names[h] = s
            gow1.hash.count = gow1.hash.count + 1
        end
    end)
end)

----------------------------------------------------------------------
-- TWK hooks (always on)
----------------------------------------------------------------------
cpu.hook(addr.DC_ADD_CHILD, function()
    pcall(function()
        local parent = reg.a0
        local child  = reg.a1
        if child == 0 or not is_valid_ee_addr(child) then return end

        local hash = safe_read32(child)
        local type_flags = safe_read32(child + 0x08)
        local desc = safe_read32(child + 0x0C)
        local node_type = (type_flags >> 1) & 0xF

        local type_name = DC_TYPE_NAMES[node_type] or string.format("t%d", node_type)
        local name = gow1.hash.names[hash] or string.format("0x%08X", hash)

        local parent_path = ""
        if parent ~= 0 and is_valid_ee_addr(parent) then
            parent_path = gow1.twk.dc_build_path(parent)
        end
        local path = parent_path ~= "" and (parent_path .. "/" .. name) or name

        local alloc = mem.zone_find_containing(child)
        if alloc then
            mem.zone_tag(alloc.address, "twk", type_name)
            mem.zone_tag(alloc.address, "twk_name", name)
            mem.zone_tag(alloc.address, "twk_path", path)

            local field_type = DC_FIELD_DESCS[desc]
            if field_type then
                mem.zone_tag(alloc.address, "twk_field", field_type)
            end

            gow1.twk.tag_count = gow1.twk.tag_count + 1
        end
    end)
end)

cpu.hook(addr.DC_INIT_NODE_NEW, function()
    pcall(function()
        local node = reg.a0
        local hash = reg.a1
        if node == 0 or not is_valid_ee_addr(node) then return end

        local name = gow1.hash.names[hash] or string.format("0x%08X", hash)

        local alloc = mem.zone_find_containing(node)
        if alloc then
            mem.zone_tag(alloc.address, "twk_name", name)
            gow1.twk.tag_count = gow1.twk.tag_count + 1
        end
    end)
end)

cpu.hook(addr.TWK_STRING_TABLE, function()
    pcall(function()
        local a0 = reg.a0
        if a0 == 0 then return end
        local name = read_cstring(a0 + 8, 24)
        local wad = get_current_wad_name()
        log.info("ResDump", string.format("TWK tag=0x71 '%s' [%s]", name, wad))
        gow1.twk.resources[#gow1.twk.resources + 1] = {name = name, tag = 0x71, wad = wad}
    end)
end)

cpu.hook(addr.TWK_SYMBOL_TABLE, function()
    pcall(function()
        local a1 = reg.a1
        if a1 == 0 then return end
        local path = read_cstring(a1 + 4, 64)
        local wad = get_current_wad_name()
        log.info("ResDump", string.format("TWK tag=0x72 symbol='%s' [%s]", path, wad))
        gow1.twk.resources[#gow1.twk.resources + 1] = {name = path, tag = 0x72, wad = wad}
    end)
end)

----------------------------------------------------------------------
-- Animation hooks (always on)
----------------------------------------------------------------------
local ANM_TYPE_NAMES = {
    [0] = "Matrix", [3] = "Float", [4] = "Int", [5] = "Bool",
    [6] = "Generic", [8] = "UV", [9] = "Int2Int16", [10] = "Effects",
    [11] = "SoundEmitter", [12] = "Vertex", [13] = "BlendSet",
}

local _cur_anm_name = nil

cpu.hook(addr.ANM_CREATE_LIST, function()
    pcall(function()
        local client = reg.a0
        if client == 0 then return end
        local parm = safe_read32(client + 0x1C)
        if parm == 0 then _cur_anm_name = nil; return end
        local alloc = mem.zone_find_containing(parm)
        if alloc and alloc.tags and alloc.tags.name then
            _cur_anm_name = alloc.tags.name
        else
            _cur_anm_name = string.format("anm@0x%08X", parm)
        end
    end)
end)

local _pending_anm_type = nil
cpu.hook(addr.ANM_POOL_ALLOC, function()
    _pending_anm_type = reg.a1
end)

cpu.hook(addr.ANM_POOL_ALLOC_RET, function()
    pcall(function()
        local anim_type = _pending_anm_type
        _pending_anm_type = nil
        local ptr = reg.v0
        if ptr == 0 then return end

        local type_name = ANM_TYPE_NAMES[anim_type] or string.format("anm%d", anim_type or -1)
        local alloc = mem.zone_find_containing(ptr)
        if alloc then
            mem.zone_tag(alloc.address, "name",
                (_cur_anm_name or "?") .. "#" .. type_name)
            mem.zone_tag(alloc.address, "server", "AnimServer")
        end
    end)
end)

----------------------------------------------------------------------
-- Entity::Info hook (always on) — game compiled it as a no-op stub,
-- we capture the format string and redirect to Lua log.
----------------------------------------------------------------------
cpu.hook(addr.ENTITY_INFO, function()
    pcall(function()
        local fmt_addr = reg.a2
        if fmt_addr == 0 then return end
        local fmt = read_cstring(fmt_addr, 128)
        if fmt == "" then return end
        log.info("Entity", string.format("type=%d %s", reg.a1, fmt))
    end)
end)

----------------------------------------------------------------------
-- DMA hook (always on)
----------------------------------------------------------------------
cpu.hook(addr.DMA_KICK, function()
    pcall(function()
        local channel   = reg.a0
        local first_loc = mem.read32(addr.DMA_FIRSTLOC)
        if first_loc == 0 or first_loc >= EE_RAM_MAX then return end
        gow1.dma.kick_count = gow1.dma.kick_count + 1
        gow1.dma.last_addr    = first_loc
        gow1.dma.last_channel = channel
        gow1.dma.last_kicks_idx = (gow1.dma.last_kicks_idx % gow1.dma.last_kicks_max) + 1
        gow1.dma.last_kicks[gow1.dma.last_kicks_idx] = {
            kick_num = gow1.dma.kick_count, channel = channel, first_loc = first_loc
        }
        if gow1.dma.kick_callback then
            gow1.dma.kick_callback(channel, first_loc, cpu.capture_stack())
        end
    end)
end)

log.info("GOW1", string.format("core loaded (res=%d captured, hash tracker on, dc tree tagging on)", gow1.res.capture_count))
