using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP;

internal sealed class McpServer : IDisposable
{
    private readonly HttpListener listener;
    private readonly byte[] key;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string,long> seen = new();
    private readonly SemaphoreSlim capacity = new(12);
    private readonly ToolsList tools;
    public int Port { get; }
    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public string Endpoint => PortRange.Url(Port);

    public McpServer(ToolsList tools)
    {
        this.tools = tools;
        var occupied = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        for (int port = PortRange.First; port < PortRange.First + PortRange.Count; port++)
        {
            if (occupied.Any(endpoint => endpoint.Port == port)) continue;
            var candidate = new HttpListener();
            candidate.Prefixes.Add(PortRange.Url(port));
            try { candidate.Start(); }
            catch (HttpListenerException e) when (e.ErrorCode is 183 or 32 or 10048)
            {
                candidate.Close();
                continue;
            }
            catch { candidate.Close(); throw; }
            Port = port;
            listener = candidate;
            try { key = SessionKey.Create(port); }
            catch { listener.Close(); throw; }
            _ = Task.Run(Listen);
            return;
        }
        throw new IOException($"Ports {PortRange.First}–{PortRange.First + PortRange.Count - 1} are occupied. Free a port and retry.");
    }

    private async Task Listen()
    {
        while (!lifetime.IsCancellationRequested)
        {
            try
            {
                var context = await listener.GetContextAsync();
                if (!capacity.Wait(0))
                {
                    context.Response.StatusCode = 503;
                    context.Response.Close();
                    continue;
                }
                _ = Task.Run(() => Serve(context));
            }
            catch (Exception) when (lifetime.IsCancellationRequested) { return; }
            catch (HttpListenerException) { if (!listener.IsListening) return; }
        }
    }

    private bool Authenticate(HttpListenerRequest request, string text)
    {
        var nonce = request.Headers[SessionKey.Challenge];
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (nonce == null || nonce.Length > 64 || !long.TryParse(nonce.Split('.')[0], out var timestamp)
            || timestamp < now - 60 || timestamp > now + 60 ||
            !SessionKey.Matches(request.Headers[SessionKey.Header], SessionKey.Sign(key, nonce, text))) return false;
        lock (seen)
        {
            foreach (var old in seen.Where(x => x.Value < now - 60).Select(x => x.Key).ToArray()) seen.Remove(old);
            if (seen.ContainsKey(nonce)) return false;
            seen.Add(nonce, timestamp);
            return true;
        }
    }

    private async Task Serve(HttpListenerContext context)
    {
        var req = context.Request;
        var res = context.Response;
        try
        {
            res.StatusCode = 403;
            if (!IPAddress.IsLoopback(req.RemoteEndPoint.Address) || req.Headers["Origin"] != null ||
                req.RawUrl != "/" || req.HttpMethod is not ("GET" or "POST")) return;
            string body = "GET";
            if (req.HttpMethod == "POST")
            {
                if (req.ContentLength64 < 1 || req.ContentLength64 > 1024 * 1024) { res.StatusCode = 413; return; }
                using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
                body = await reader.ReadToEndAsync();
                if (body == "GET") return;
            }
            if (!Authenticate(req, body)) return;
            var reply = body == "GET" ? Protocol.Json(tools.Snapshot(this)) : await Process(body);
            if (reply == null) { res.StatusCode = 204; return; }
            var data = Encoding.UTF8.GetBytes(reply);
            res.StatusCode = 200;
            res.ContentType = "application/json; charset=utf-8";
            res.Headers[SessionKey.Header] = SessionKey.Sign(key, req.Headers[SessionKey.Challenge], "response:" + reply);
            res.ContentLength64 = data.Length;
            await res.OutputStream.WriteAsync(data, 0, data.Length);
        }
        catch (Exception) { try { res.Abort(); } catch (ObjectDisposedException) { } }
        finally
        {
            capacity.Release();
            try { res.Close(); } catch (Exception) { }
        }
    }

    private Task<string> Process(string body) => Protocol.Handle(body, async (id, method, parameters) =>
    {
        switch (method)
        {
            case "initialize": return Protocol.Reply(id, Protocol.Initialize("revit-mcp", parameters));
            case "tools/list": return Protocol.Reply(id, new { tools = tools.Definitions });
            case "tools/call":
                var target = Protocol.Read<JObject>(body)["target"];
                var session = tools.Snapshot(this);
                if ((string)target?["sessionId"] != SessionId || (string)target?["documentId"] != session.DocumentId)
                    return Protocol.ToolResult(id, new { error = "Target changed. Call get_live_revit_sessions." }, true);
                var (name, args) = Protocol.Call(parameters);
                return await tools.Call(id, name, args, session, lifetime.Token);
            default: throw new RpcError(-32601, "Unknown method");
        }
    });

    public void Dispose()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        try { File.Delete(SessionKey.PathFor(Port)); }
        catch (IOException) { }
        finally { listener.Close(); }
    }
}
