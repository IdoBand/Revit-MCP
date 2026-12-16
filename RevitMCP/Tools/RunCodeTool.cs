using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace RevitMCP;

internal sealed class RunCodeRequest
{
    public string Code { get; set; }
}

internal sealed class RunCodeResult
{
    public bool Success => Error == null;
    public object Result { get; set; }
    public long ExecutionTimeMs { get; set; }
    public string Error { get; set; }
    public string[] Diagnostics { get; set; }
}

internal sealed class RunCodeTool : RevitTool<RunCodeRequest, RunCodeResult>
{
    private readonly Func<string, string, CancellationToken, Task<RunCodeResult>> run;
    private long since;
    public long Started => Interlocked.Read(ref since);

    public RunCodeTool(Func<string, string, CancellationToken, Task<RunCodeResult>> run)
        : base("run_code", "Run trusted C# in Revit. Supply a synchronous method body using doc and uiApp. Use explicit transactions for changes. Return plain data. System, System.Collections.Generic, System.Linq, Autodesk.Revit.DB and Autodesk.Revit.UI are imported.")
        => this.run = run;

    protected override bool IsError(RunCodeResult result) => !result.Success;

    protected override async Task<RunCodeResult> Execute(RunCodeRequest input, RevitSession session, CancellationToken token)
    {
        if (session.DocumentId == null) return new RunCodeResult { Error = "Open a Revit document first." };
        if (Interlocked.CompareExchange(ref since, DateTime.UtcNow.Ticks, 0) != 0)
            return new RunCodeResult { Error = "Another run_code call is active." };
        var watch = Stopwatch.StartNew();
        try
        {
            var result = await run(input.Code, session.DocumentId, token);
            result.ExecutionTimeMs = watch.ElapsedMilliseconds;
            return result;
        }
        catch (Exception e)
        {
            return new RunCodeResult { Error = e.GetBaseException().Message, ExecutionTimeMs = watch.ElapsedMilliseconds };
        }
        finally { Interlocked.Exchange(ref since, 0); }
    }
}
