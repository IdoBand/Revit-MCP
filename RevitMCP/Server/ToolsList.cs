using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP;

internal sealed class ToolsList
{
    private readonly Func<RevitSession> status;
    private readonly RunCodeTool codeTool;
    private readonly Dictionary<string, ITool> tools;
    public IEnumerable<ToolDefinition> Definitions => tools.Values.Select(t => t.Definition);

    public ToolsList(Func<RevitSession> status, Func<string, string, CancellationToken, Task<RunCodeResult>> run)
    {
        this.status = status;
        codeTool = new RunCodeTool(run);
        tools = new ITool[] { new StatusTool(), codeTool }.ToDictionary(t => t.Definition.Name);
    }

    public RevitSession Snapshot(McpServer server)
    {
        var snapshot = status();
        snapshot.SessionId = server.SessionId;
        snapshot.Port = server.Port;
        long started = codeTool.Started;
        if (started != 0)
        {
            snapshot.Busy = true;
            snapshot.Since = new DateTime(started, DateTimeKind.Utc);
            snapshot.RunningTool = codeTool.Definition.Name;
        }
        return snapshot;
    }

    public Task<string> Call(JToken id, string name, JObject args, RevitSession session, CancellationToken token)
    {
        if (!tools.TryGetValue(name, out var tool)) throw new RpcError(-32602, "Unknown Revit tool");
        return tool.Invoke(id, args, session, token);
    }
}
