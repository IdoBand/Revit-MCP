using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace RevitMCP;

internal sealed class ToolDefinition
{
    public string Name { get; set; }
    public string Description { get; set; }
    public JObject InputSchema { get; set; }

    public static ToolDefinition Create(string name, string description, params string[] fields)
    {
        var schema = new JObject
        {
            ["type"] = "object", ["properties"] = new JObject(),
            ["required"] = new JArray(), ["additionalProperties"] = false
        };
        var tool = new ToolDefinition { Name = name, Description = description, InputSchema = schema };
        foreach (var field in fields) tool.Require(field);
        return tool;
    }

    public void Require(string field)
    {
        InputSchema["properties"][field] = new JObject { ["type"] = "string", ["minLength"] = 1 };
        ((JArray)InputSchema["required"]).Add(field);
    }

    public void Validate(JObject args)
    {
        var required = InputSchema["required"].Values<string>().ToArray();
        foreach (var key in required)
            if (args[key]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)args[key]))
                throw new RpcError(-32602, "Expected a non-empty string for " + key);
        if (args.Properties().Any(p => InputSchema["properties"][p.Name] == null))
            throw new RpcError(-32602, "Unexpected tool argument");
    }
}

internal sealed class RpcError : Exception
{
    public int Code { get; }
    public RpcError(int code, string message) : base(message) => Code = code;
}

internal static class Protocol
{
    public static readonly string ProductVersion = typeof(Protocol).Assembly.GetName().Version.ToString(3);

    private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        DateParseHandling = DateParseHandling.None,
        MaxDepth = 64
    };
    public static string Json(object data) => JsonConvert.SerializeObject(data, Settings);
    public static T Read<T>(string json) => JsonConvert.DeserializeObject<T>(json, Settings);
    public static string Reply(JToken id, object result) => Json(new { jsonrpc = "2.0", id, result });
    public static string Error(JToken id, int code, string message) =>
        Json(new { jsonrpc = "2.0", id, error = new { code, message } });
    public static string ToolResult(JToken id, object value, bool isError = false) =>
        Reply(id, new { content = new[] { new { type = "text", text = Json(value) } }, isError });

    public static object Initialize(string name, JObject args, bool listChanged = false, string instructions = null)
    {
        var version = args.Value<string>("protocolVersion");
        return new
        {
            protocolVersion = version is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"
                ? version : "2025-11-25",
            capabilities = new { tools = new { listChanged } },
            serverInfo = new { name, version = ProductVersion },
            instructions = instructions ?? "Select a live Revit session before running tools. Only run trusted C#."
        };
    }

    public static async System.Threading.Tasks.Task<string> Handle(string text,
        Func<JToken, string, JObject, System.Threading.Tasks.Task<string>> dispatch)
    {
        JToken id = null;
        try
        {
            var obj = Read<JToken>(text) as JObject;
            if (obj == null || obj.Value<string>("jsonrpc") != "2.0" || obj["method"]?.Type != JTokenType.String)
                return Error(null, -32600, "Invalid request");
            id = obj["id"];
            if (id == null) return null;
            if (id.Type != JTokenType.Integer && id.Type != JTokenType.String)
                return Error(null, -32600, "Invalid request ID");
            var args = obj["params"] == null ? new JObject() : obj["params"] as JObject;
            if (args == null) throw new RpcError(-32602, "Expected object parameters");
            var method = (string)obj["method"];
            if (method == "ping") return Reply(id, new { });
            return await dispatch(id, method, args).ConfigureAwait(false);
        }
        catch (RpcError e) { return Error(id, e.Code, e.Message); }
        catch (JsonException) { return Error(id, -32700, "Invalid JSON"); }
        catch (Exception e) { return Error(id, -32603, e.Message); }
    }

    public static (string Name, JObject Args) Call(JObject parameters)
    {
        if (parameters["name"]?.Type != JTokenType.String) throw new RpcError(-32602, "Missing tool name");
        var args = parameters["arguments"] ?? new JObject();
        if (!(args is JObject obj)) throw new RpcError(-32602, "Expected an arguments object");
        return ((string)parameters["name"], obj);
    }
}
