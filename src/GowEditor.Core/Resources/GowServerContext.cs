using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

/// Resource wrapper for server context headers (svrMultiServerParm).
/// These are Inst30 tags with magic 0x80000000 | serverIndex (e.g., GFXX, TXRX, MATX, etc.).
/// Each server type has its own MaxClients allocation which determines
/// client array sizes in svr::LoadClient_ContextFactory @ 0x178e60.
public class GowServerContext : Resource
{
    public ServerContextParm ParmData { get; set; } = new();

    public string ServerName => ServerRegistry.GetName(ParmData.ServerIndex);

    public static GowServerContext CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "ServerCtx");
        var serverCtx = new GowServerContext
        {
            ParmData = ServerContextParm.Parse(buf)
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            ParseLog.WriteYaml("data.yaml", new
            {
                magic = $"0x{serverCtx.ParmData.Magic:X8}",
                serverIndex = $"0x{serverCtx.ParmData.ServerIndex:X2}",
                serverName = serverCtx.ServerName,
                maxClients = serverCtx.ParmData.MaxClients,
                maxConnections = serverCtx.ParmData.MaxConnections,
                priority = serverCtx.ParmData.Priority,
                dataSize = serverCtx.ParmData.DataSize,
            });
        }

        serverCtx.Metadata.Type = "GowServerContext";
        return serverCtx;
    }
}
