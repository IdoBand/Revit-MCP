using System.Threading;
using System.Threading.Tasks;

namespace RevitMCP;

internal sealed class EmptyRequest { }

internal sealed class StatusTool : RevitTool<EmptyRequest, RevitSession>
{
    public StatusTool() : base("status", "Check the selected Revit session, document and activity.") { }

    protected override Task<RevitSession> Execute(EmptyRequest input, RevitSession session, CancellationToken token)
        => Task.FromResult(session);
}
