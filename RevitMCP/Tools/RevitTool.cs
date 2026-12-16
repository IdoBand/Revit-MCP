using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitMCP;

internal interface ITool
{
    ToolDefinition Definition { get; }
    Task<string> Invoke(JToken id, JObject arguments, RevitSession session, CancellationToken token);
}

internal abstract class RevitTool<TInput, TResult> : ITool
{
    public ToolDefinition Definition { get; }

    protected RevitTool(string name, string description)
    {
        var fields = typeof(TInput).GetProperties();
        if (fields.Any(p => p.PropertyType != typeof(string)))
            throw new InvalidOperationException("Only required string arguments are supported.");
        Definition = ToolDefinition.Create(name, description, fields.Select(p =>
            char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1)).ToArray());
    }

    public async Task<string> Invoke(JToken id, JObject arguments, RevitSession session, CancellationToken token)
    {
        Definition.Validate(arguments);
        var result = await Execute(arguments.ToObject<TInput>(), session, token);
        return Protocol.ToolResult(id, result, IsError(result));
    }

    protected virtual bool IsError(TResult result) => false;
    protected abstract Task<TResult> Execute(TInput input, RevitSession session, CancellationToken token);
}
