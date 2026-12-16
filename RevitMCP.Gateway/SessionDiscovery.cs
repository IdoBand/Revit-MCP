using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP.Gateway;

internal sealed class SessionDiscovery
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    private DateTime expires;
    private RevitSession[] sessions = [];

    public async Task<RevitSession[]> Scan(bool refresh = false)
    {
        if (!refresh && DateTime.UtcNow < expires) return sessions;
        var results = await Task.WhenAll(Enumerable.Range(PortRange.First, PortRange.Count).Select(Probe));
        sessions = results.Where(s => s != null).ToArray();
        expires = DateTime.UtcNow.AddSeconds(3);
        return sessions;
    }

    private static async Task<RevitSession> Probe(int port)
    {
        try
        {
            var json = await Send(port, null);
            var session = Protocol.Read<RevitSession>(json);
            return session.Port == port && session.Server == "Revit MCP Server" &&
                !string.IsNullOrWhiteSpace(session.SessionId) ? session : null;
        }
        catch (Exception) { return null; }
    }

    public static Task<string> Forward(RevitSession session, JToken id, string method, object parameters)
    {
        var body = Protocol.Json(new { jsonrpc = "2.0", id, method, @params = parameters,
            target = new { session.SessionId, session.DocumentId } });
        return Send(session.Port, body);
    }

    private static async Task<string> Send(int port, string body)
    {
        var key = await File.ReadAllBytesAsync(SessionKey.PathFor(port));
        if (key.Length != 32) throw new IOException("Invalid session key.");
        var nonce = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "." + Guid.NewGuid().ToString("N");
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, PortRange.Url(port));
        request.Headers.Add(SessionKey.Challenge, nonce);
        request.Headers.Add(SessionKey.Header, SessionKey.Sign(key, nonce, body ?? "GET"));
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var deadline = new System.Threading.CancellationTokenSource(
            body == null ? TimeSpan.FromMilliseconds(1500) : TimeSpan.FromMinutes(3));
        using var response = await Client.SendAsync(request, deadline.Token);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync();
        if (!response.Headers.TryGetValues(SessionKey.Header, out var proofs) ||
            !SessionKey.Matches(proofs.Single(), SessionKey.Sign(key, nonce, "response:" + text)))
            throw new IOException("Unexpected Revit response.");
        return text;
    }
}
