using System;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace RevitMCP;

public sealed class App : IExternalApplication
{
    internal static App Instance { get; private set; }
    private RevitDispatcher dispatcher;
    private ControlWindow window;
    private McpServer server;

    public Result OnStartup(UIControlledApplication app)
    {
        Instance = this;
        const string tab = "Revit MCP";
        app.CreateRibbonTab(tab);
        var panel = app.CreateRibbonPanel(tab, "Connection");
        panel.AddItem(new PushButtonData("RevitMCP.Control", "MCP\nServer",
            Assembly.GetExecutingAssembly().Location, typeof(Command).FullName)
        {
            LargeImage = LoadIcon(32),
            Image = LoadIcon(16),
            ToolTip = "Open the Revit MCP window to start or stop the server and copy its endpoint.",
            AvailabilityClassName = typeof(ServerAvailability).FullName
        });
        app.Idling += Idle;
        return Result.Succeeded;
    }

    private static BitmapImage LoadIcon(int size)
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("RevitMCP.Icons.mcp.png");
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = size;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Idle(object sender, IdlingEventArgs e)
    {
        if (server != null && sender is UIApplication ui) dispatcher.Refresh(ui);
    }

    internal void Show(UIApplication ui)
    {
        dispatcher ??= new RevitDispatcher(ui);
        dispatcher.Refresh(ui);
        if (window == null)
        {
            window = new ControlWindow(Handle);
            window.Closed += (_, _) => window = null;
            var owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(window).Owner = owner;
            window.Show();
        }
        if (window.WindowState == System.Windows.WindowState.Minimized)
            window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
    }

    private object Handle(string command)
    {
        string error = null;
        try
        {
            if (command == "start") server ??= new McpServer(dispatcher.Tools);
            if (command == "stop") Stop();
        }
        catch (Exception e) { error = e.Message; }
        return new { endpoint = server?.Endpoint, error };
    }

    private void Stop()
    {
        var active = server;
        server = null;
        active?.Dispose();
    }

    public Result OnShutdown(UIControlledApplication app)
    {
        app.Idling -= Idle;
        window?.Close();
        Stop();
        dispatcher?.Dispose();
        Instance = null;
        return Result.Succeeded;
    }
}

public sealed class ServerAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}

[Transaction(TransactionMode.Manual)]
public sealed class Command : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        try
        {
            App.Instance.Show(data.Application);
            return Result.Succeeded;
        }
        catch (Exception e) { message = e.Message; return Result.Failed; }
    }
}
