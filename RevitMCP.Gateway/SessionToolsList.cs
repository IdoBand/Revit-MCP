using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP.Gateway;

internal static class SessionToolsList
{
    public static readonly ToolDefinition Sessions = ToolDefinition.Create("get_live_revit_sessions",
        "Refresh the startup list of running Revit sessions. Use the chosen sessionId as revit_session.");
    public static readonly ToolDefinition Tools = ToolDefinition.Create("get_tools_list",
        "Inspect the selected Revit session's tools.", "revit_session");

    public static async Task<ToolDefinition[]> Read(RevitSession session)
    {
        var response = await SessionDiscovery.Forward(session, 1, "tools/list", new { });
        var tools = Protocol.Read<JObject>(response)["result"]?["tools"]?.ToObject<ToolDefinition[]>()
            ?? throw new InvalidOperationException("Could not read this session's tools.");
        foreach (var tool in tools) tool.Require("revit_session");
        return tools;
    }

    private static async Task<ToolDefinition[]> TryRead(RevitSession session)
    {
        try { return await Read(session); }
        catch (Exception) { return []; }
    }

    public static async Task<List<ToolDefinition>> Merge(RevitSession[] sessions)
    {
        var results = new List<ToolDefinition> { Sessions, Tools };
        var lists = await Task.WhenAll(sessions.Select(TryRead));
        foreach (var group in lists.SelectMany(list => list).GroupBy(t => t.Name))
        {
            var tool = group.First();
            if (results.Any(t => t.Name == tool.Name)) continue;
            if (group.Count() != sessions.Length || group.Any(t => !JToken.DeepEquals(t.InputSchema, tool.InputSchema)))
                tool.Description += " Availability or inputs vary. Check get_tools_list for this session.";
            results.Add(tool);
        }
        return results;
    }
}
