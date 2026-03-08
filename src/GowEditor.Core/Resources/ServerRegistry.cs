namespace GowEditor.Core.Resources;

/// Static lookup table mapping server indices to names.
/// From reversed SERVER_REGISTRY.md and svr::LoadClient_ContextFactory @ 0x178e60.
public static class ServerRegistry
{
    public static string GetName(int index) => index switch
    {
        0x01 => "GOServer",
        0x02 => "renPrimMaster",
        0x03 => "AnimServer",
        0x04 => "ScriptServer",
        0x05 => "Master_Server",
        0x06 => "LightServer",
        0x07 => "TextureServer",
        0x08 => "MatServer",
        0x09 => "CameraServer",
        0x0A => "ProServer",
        0x0B => "EpiServer",
        0x0C => "GfxClutServer",
        0x0D => "renMasterSvr",
        0x0E => "renTriStripSvr",
        0x0F => "renModelServer",
        0x10 => "ServerID_16",
        0x11 => "CollisionServer",
        0x13 => "renParticleSvr",
        0x14 => "WaypointServer",
        0x15 => "EvtServer",
        0x17 => "BhvrServer",
        0x18 => "SoundServer",
        0x1A => "EmitterServer",
        0x1B => "WadServer",
        0x1C => "renEEPrimSvr",
        0x1D => "renSTriStripSvr",
        0x1E => "EffectsServer",
        0x20 => "renPtclPrimSvr",
        0x21 => "renFlashServer",
        0x22 => "renFlashPrimSvr",
        0x23 => "renLineServer",
        0x24 => "renLStripSvr",
        0x27 => "renShadowServer",
        _ => $"Server_{index:X2}"
    };

    /// Known 4-character IFF context prefixes registered via EngineServerContext
    public static string? GetContextPrefix(int index) => index switch
    {
        0x03 => "ANMX",
        0x04 => "SCRX",
        0x06 => "LGTX",
        0x07 => "TXRX",
        0x08 => "MATX",
        0x09 => "CAMX",
        0x0C => "GFXX",
        0x0F => "MDLX",
        0x11 => "COLX",
        0x13 => "PRTX",
        0x14 => "WYPX",
        0x17 => "BHVX",
        0x18 => "SNDX",
        0x1A => "EMTX",
        0x1B => "WAD_",
        0x1C => "EEPR",
        0x1E => "FX__",
        0x21 => "FLPX",
        0x23 => "LINE",
        0x27 => "SHGX",
        _ => null
    };

    /// Default MaxClients for each server type (observed across all WADs)
    public static uint GetDefaultMaxClients(int index) => index switch
    {
        0x07 => 800,   // TextureServer
        0x0C => 1024,  // GfxClutServer
        0x18 => 768,   // SoundServer
        0x21 => 100,   // renFlashServer
        0x1B => 0,     // WadServer (uses extra data instead)
        _ => 512       // Default for most servers
    };
}
