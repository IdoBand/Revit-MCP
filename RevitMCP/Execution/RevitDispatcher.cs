using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitMCP;

internal sealed class RevitDispatcher : IExternalEventHandler, IDisposable
{
    private readonly ExternalEvent externalEvent;
    private readonly int pid = Process.GetCurrentProcess().Id;
    private volatile RevitSession snapshot = new RevitSession();
    private Work pending;
    public ToolsList Tools { get; }

    public RevitDispatcher(UIApplication app)
    {
        externalEvent = ExternalEvent.Create(this);
        Refresh(app);
        Tools = new ToolsList(Status, Run);
    }

    public Document Refresh(UIApplication app)
    {
        var doc = app.ActiveUIDocument?.Document;
        snapshot = new RevitSession
        {
            RevitVersion = app.Application.VersionNumber, Pid = pid,
            AddinVersion = typeof(App).Assembly.GetName().Version.ToString(),
            DocumentTitle = doc?.Title, DocumentPath = doc?.PathName,
            DocumentId = doc?.GetHashCode().ToString("X8"), Timestamp = DateTime.UtcNow
        };
        return doc;
    }

    private RevitSession Status()
    {
        var value = snapshot;
        return new RevitSession
        {
            RevitVersion = value.RevitVersion, Pid = value.Pid, AddinVersion = value.AddinVersion,
            DocumentTitle = value.DocumentTitle, DocumentPath = value.DocumentPath,
            DocumentId = value.DocumentId, Timestamp = value.Timestamp
        };
    }

    private sealed class Work
    {
        public string Target;
        public byte[] Bytes;
        public readonly TaskCompletionSource<RunCodeResult> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task<RunCodeResult> Run(string code, string target, CancellationToken stop)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        var bytes = RoslynCompiler.Compile(code, token, out var errors);
        if (bytes == null) return new RunCodeResult { Error = "Compilation failed", Diagnostics = errors };
        var item = new Work { Target = target, Bytes = bytes };
        token.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref pending, item, null) != null)
            throw new InvalidOperationException("A request is already queued.");
        using var registration = token.Register(() =>
        {
            if (Interlocked.CompareExchange(ref pending, null, item) == item)
                item.Done.TrySetException(new OperationCanceledException("Stopped or timed out before Revit execution."));
        });
        try
        {
            token.ThrowIfCancellationRequested();
            var state = externalEvent.Raise();
            if (state != ExternalEventRequest.Accepted && state != ExternalEventRequest.Pending)
                throw new InvalidOperationException("Revit rejected the external event: " + state);
            return await item.Done.Task.ConfigureAwait(false);
        }
        finally { Interlocked.CompareExchange(ref pending, null, item); }
    }

    public void Execute(UIApplication app)
    {
        var item = Interlocked.Exchange(ref pending, null);
        if (item == null) return;
        try
        {
            var doc = Refresh(app);
            if (doc == null || snapshot.DocumentId != item.Target)
                throw new InvalidOperationException("Active document changed. Refresh sessions.");
            var result = RoslynCompiler.Invoke(item.Bytes, app, doc);
            item.Done.TrySetResult(new RunCodeResult { Result = result });
        }
        catch (Exception ex) { item.Done.TrySetException(ex); }
    }

    public string GetName() => "Revit MCP";
    public void Dispose() => externalEvent.Dispose();
}
