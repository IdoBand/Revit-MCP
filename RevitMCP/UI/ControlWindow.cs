using System;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RevitMCP;

internal sealed class ControlWindow : Window
{
    private readonly WebView2 view = new();
    private bool closed;

    public ControlWindow(Func<string, object> handle)
    {
        Title = "Revit MCP";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        view.Width = 420;
        view.Height = 300;
        Content = view;
        Closed += (_, _) => { closed = true; view.Dispose(); };
        Loaded += async (_, _) =>
        {
            try
            {
                var folder = Path.Combine(Path.GetDirectoryName(typeof(App).Assembly.Location), "UI", "Web");
                var page = new Uri(Path.Combine(folder, "index.html")).AbsoluteUri;
                var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RevitMCP", "WebView2");
                view.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = profile };
                await view.EnsureCoreWebView2Async();
                if (closed) return;
                var core = view.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != page;
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    const string repository = "https://github.com/IdoBand/Revit-MCP";
                    if (closed || !e.IsUserInitiated || core.Source != page || e.Uri != repository) return;
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(repository)
                        {
                            UseShellExecute = true
                        });
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        MessageBox.Show(this, "Open this link in your browser: " + repository, Title);
                    }
                };
                core.WebMessageReceived += (_, e) =>
                {
                    if (closed || e.Source != page) return;
                    var command = e.WebMessageAsJson;
                    if (command is "\"status\"" or "\"start\"" or "\"stop\"")
                        core.PostWebMessageAsJson(Protocol.Json(handle(e.TryGetWebMessageAsString())));
                };
                core.Navigate(page);
            }
            catch (Exception ex)
            {
                if (!closed)
                {
                    MessageBox.Show(this, ex.Message, "Unable to open WebView2");
                    Close();
                }
            }
        };
    }
}
