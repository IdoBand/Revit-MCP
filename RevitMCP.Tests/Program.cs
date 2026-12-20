using System.Diagnostics;
using System.Net;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCP;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

var mode = new DirectoryInfo(AppContext.BaseDirectory).Parent.Name;
var gateway = Path.GetFullPath($"../../../../RevitMCP.Gateway/bin/{mode}/net10.0/RevitMCP.Gateway.dll", AppContext.BaseDirectory);
using var child = Process.Start(new ProcessStartInfo("dotnet", $"\"{gateway}\"")
{
    RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
});
try
{
    var id = 0;
    async Task<JObject> Request(string method, object parameters)
    {
        var serial = ++id;
        await child.StandardInput.WriteLineAsync(Protocol.Json(new { jsonrpc = "2.0", id = serial, method, @params = parameters }));
        var line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
        var response = JObject.Parse(line);
        if (response.Value<int>("id") != serial) throw new Exception(line);
        return response;
    }
    async Task<JObject> Call(string name, object arguments)
    {
        var reply = await Request("tools/call", new { name, arguments });
        return JObject.Parse((string)reply["result"]?["content"]?[0]?["text"] ?? throw new Exception(reply.ToString()));
    }
    var init = await Request("initialize", new { protocolVersion = "2025-06-18" });
    Check((string)init["result"]["serverInfo"]["name"] == "revit-mcp-gateway", "initialize");
    var releaseVersion = typeof(Program).Assembly.GetName().Version.ToString(3);
    Check((string)init["result"]["serverInfo"]["version"] == releaseVersion, "gateway release version");
    Check(((string)init["result"]["instructions"]).Contains("No live Revit sessions"), "empty startup snapshot");
    async Task<JArray> RestartGateway()
    {
        child.StandardInput.Close();
        Check(child.WaitForExit(5000), "gateway stopped before restart");
        child.Start();
        var reply = await Request("initialize", new { protocolVersion = "2025-06-18" });
        await child.StandardInput.WriteLineAsync(Protocol.Json(new { jsonrpc = "2.0", method = "notifications/initialized" }));
        var instructions = (string)reply["result"]["instructions"];
        return JArray.Parse(instructions.Split('\n').Last());
    }
    await child.StandardInput.WriteLineAsync(Protocol.Json(new { jsonrpc = "2.0", method = "notifications/initialized" }));
    Check((await Request("ping", new { }))["result"] != null, "notification and ping");
    await child.StandardInput.WriteLineAsync("{");
    Check((int)JObject.Parse(await child.StandardOutput.ReadLineAsync())["error"]["code"] == -32700, "malformed input");
    Check((await Request("tools/list", new { }))["result"]["tools"].Count() == 2, "gateway without sessions");
    using var occupied = new System.Net.Sockets.TcpListener(IPAddress.Loopback, PortRange.First);
    occupied.Start();
    var app = new UIApplication { Document = new Document { Title = "A" } };
    using var dispatcher = new RevitDispatcher(app);
    using var a = new McpServer(dispatcher.Tools);
    Check(dispatcher.Tools.Snapshot(a).AddinVersion == releaseVersion, "add-in release version");
    using var b = new McpServer(new ToolsList(() => new RevitSession { DocumentTitle = "B", DocumentId = "b" },
        (_, _, _) => throw new Exception("Wrong session")));
    Check(a.Port == 5501 && a.Port < b.Port && b.Port < 5510, "skip unrelated listener");
    var extra = new List<McpServer>();
    try
    {
        while (extra.Count < PortRange.Count) extra.Add(new McpServer(dispatcher.Tools));
        throw new Exception("No range limit");
    }
    catch (IOException e) when (e.Message.Contains("occupied"))
    {
        Check(extra.Count == 7, "port range exhausted");
    }
    finally { foreach (var server in extra) server.Dispose(); }
    occupied.Stop();
    using (var reused = new McpServer(dispatcher.Tools)) Check(reused.Port == 5500, "return to first available port");
    occupied.Start();
    using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
    Check((await http.GetAsync(a.Endpoint)).StatusCode == HttpStatusCode.Forbidden, "unsigned request denied");
    Check((await Call("status", new { revit_session = a.SessionId }))["error"] != null, "list sessions first");
    var list = await Call("get_live_revit_sessions", new { });
    var notice = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Check((string)JObject.Parse(notice)["method"] == "notifications/tools/list_changed", "late arrival notification");
    Check(list["sessions"].Any(s => (string)s["sessionId"] == a.SessionId) &&
        list["sessions"].Any(s => (string)s["sessionId"] == b.SessionId), "two sessions: " + list["sessions"].Count());
    var startup = await RestartGateway();
    Check(startup.Count == 2 && (string)startup[0]["sessionId"] == a.SessionId &&
        (string)startup[0]["revitVersion"] == "2027" && (string)startup[0]["documentTitle"] == "A" &&
        !(bool)startup[0]["busy"] && startup[0]["documentPath"] == null &&
        (string)startup[1]["sessionId"] == b.SessionId, "handshake includes both sessions without file paths");
    Check((string)(await Call("status", new { revit_session = a.SessionId }))["documentTitle"] == "A",
        "startup session usable before tools/list or refresh");
    var tools = (await Request("tools/list", new { }))["result"]["tools"];
    Check(tools.Count() == 4 && tools.Any(t => (string)t["name"] == "run_code"),
        "merged tools after handshake");
    Check((await Call("get_live_revit_sessions", new { }))["sessions"].Count() == 2, "both sessions found after restart");
    var selected = new { revit_session = a.SessionId };
    Check((await Call("get_tools_list", selected))["tools"].Count() == 2, "two server tools");
    Check((string)(await Call("status", new { revit_session = b.SessionId }))["documentTitle"] == "B", "routing");
    Check((await Request("tools/call", new { name = "execute_code", arguments = selected }))["error"] != null, "no legacy aliases");
    Check((await Request("tools/call", new { name = "run_code", arguments = selected }))["error"] != null, "missing code");
    Task<JObject> Run(string code) => Call("run_code", new { revit_session = a.SessionId, code });
    ExternalEvent.RaiseHandler = h =>
    {
        app.Document = app.Document.NewWrapper();
        h.Execute(app);
        return ExternalEventRequest.Accepted;
    };
    var result = await Run("return doc.Title + (2+3);");
    Check((string)result["result"] == "A5", "Roslyn result " + result);
    Check((await Run("return ;;; bad code"))["diagnostics"].Any(), "compiler diagnostics");
    Check((string)(await Run("throw new Exception(\"test-error\");"))["error"] == "test-error", "runtime errors");
    ExternalEvent.RaiseHandler = _ => ExternalEventRequest.Denied;
    Check((await Run("return 7;"))["error"] != null, "rejected event");
    ExternalEvent.RaiseHandler = _ => ExternalEventRequest.Accepted;
    using (var cancel = new CancellationTokenSource())
    {
        var snapshot = dispatcher.Tools.Snapshot(a);
        var pending = dispatcher.Tools.Call(1, "run_code", new JObject { ["code"] = "return 1;" }, snapshot, cancel.Token);
        Check(dispatcher.Tools.Snapshot(a).Busy, "busy status");
        cancel.Cancel();
        Check((bool)JObject.Parse(await pending)["result"]["isError"] && !dispatcher.Tools.Snapshot(a).Busy, "queued cancellation");
    }
    ExternalEvent.RaiseHandler = h =>
    {
        app.Document = new Document { Title = "A" };
        h.Execute(app);
        return ExternalEventRequest.Accepted;
    };
    Check(((string)(await Run("return 1;"))["error"]).Contains("changed"), "document replaced with identical title");
    app.Document = null;
    dispatcher.Refresh(app);
    await Call("get_live_revit_sessions", new { });
    Check((await Call("status", selected))["documentTitle"].Type == JTokenType.Null, "status without a document");
    Check((await Run("return 1;"))["error"] != null, "reject missing document");
    b.Dispose();
    using (var replacement = new McpServer(dispatcher.Tools))
        Check(b.Port == replacement.Port && (await Call("status", new { revit_session = b.SessionId }))["error"] != null,
            "reject recycled port");
    var single = await RestartGateway();
    Check(single.Count == 1 && (string)single[0]["sessionId"] == a.SessionId &&
        single[0]["documentTitle"].Type == JTokenType.Null, "one idle session at startup");
}
catch (Exception e)
{
    Console.Error.WriteLine(e);
    Environment.ExitCode = 1;
}
finally
{
    child.StandardInput.Close();
    if (!child.WaitForExit(2000)) child.Kill();
}
