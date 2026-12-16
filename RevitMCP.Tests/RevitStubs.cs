namespace RevitMCP
{
    public class App { }
}

namespace Autodesk.Revit.DB
{
    public class Document
    {
        private static int nextId;
        private readonly int id = Interlocked.Increment(ref nextId);
        public Document NewWrapper() => (Document)MemberwiseClone();
        public override int GetHashCode() => id;
        public string Title { get; set; }
        public string PathName => Title + ".rvt";
    }
}

namespace Autodesk.Revit.UI
{
    public class UIApplication
    {
        public UIApplication Application => this;
        public string VersionNumber => "2027";
        public UIApplication ActiveUIDocument => Document == null ? null : this;
        public DB.Document Document { get; set; }
    }

    public enum ExternalEventRequest { Accepted, Pending, Denied }
    public interface IExternalEventHandler
    {
        string GetName();
        void Execute(UIApplication app);
    }

    public class ExternalEvent : IDisposable
    {
        public static Func<IExternalEventHandler, ExternalEventRequest> RaiseHandler;
        private IExternalEventHandler handler;
        public static ExternalEvent Create(IExternalEventHandler value) => new() { handler = value };
        public ExternalEventRequest Raise() => RaiseHandler(handler);
        public void Dispose() { }
    }
}
