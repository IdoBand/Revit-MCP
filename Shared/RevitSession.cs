using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RevitMCP;

internal static class PortRange
{
    public const int First = 5500;
    public const int Count = 10;
    public static string Url(int port) => $"http://localhost:{port}/";
}

internal sealed class RevitSession
{
    public string Server { get; set; } = "Revit MCP Server";
    public string SessionId { get; set; }
    public int Port { get; set; }
    public int Pid { get; set; }
    public string RevitVersion { get; set; }
    public string AddinVersion { get; set; }
    public string DocumentId { get; set; }
    public string DocumentTitle { get; set; }
    public string DocumentPath { get; set; }
    public bool Busy { get; set; }
    public string RunningTool { get; set; }
    public DateTime? Since { get; set; }
    public DateTime Timestamp { get; set; }
    public bool Success => true;
}

internal static class SessionKey
{
    public const string Header = "X-RevitMCP-Proof";
    public const string Challenge = "X-RevitMCP-Nonce";

    public static string PathFor(int port) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RevitMCP", "Sessions", port + ".key");

    public static byte[] Create(int port)
    {
        var key = new byte[32];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(key);
        var path = PathFor(port);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, key);
        return key;
    }

    public static string Sign(byte[] key, string nonce, string body)
    {
        using var mac = new HMACSHA256(key);
        return Convert.ToBase64String(mac.ComputeHash(Encoding.UTF8.GetBytes(nonce + "\n" + body)));
    }

    public static bool Matches(string actual, string expected)
    {
        if (actual == null || actual.Length != expected.Length) return false;
        int diff = 0;
        for (int i = 0; i < expected.Length; i++) diff |= actual[i] ^ expected[i];
        return diff == 0;
    }
}
