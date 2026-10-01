using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Kontur.App.Bridge;
using Kontur.App.Session;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Kontur.App;

/// <summary>The shell: one WebView2 serving ui/ from a virtual host, one bridge, one meter
/// timer. No UI logic lives here.</summary>
public partial class MainWindow : Window, IHostDialogs
{
    const string Host = "kontur.local";

    MessageBridge? _bridge;
    readonly DispatcherTimer _meters = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(2) };

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await StartAsync();
        Closing += OnClosing;
    }

    async Task StartAsync()
    {
        string ui = Path.Combine(AppContext.BaseDirectory, "ui");
        if (!File.Exists(Path.Combine(ui, "index.html")))
        {
            ShowFallback("The interface files are missing from " + ui + ". Reinstall Kontur.");
            return;
        }

        try
        {
            // Profile data under LocalAppData, not next to the exe: an installed copy in
            // Program Files has no write access to its own folder.
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "Kontur", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, data);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowFallback("Kontur needs the Microsoft Edge WebView2 Runtime. Install it from "
                         + "https://developer.microsoft.com/microsoft-edge/webview2/ and start Kontur again.");
            return;
        }

        var core = Web.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(Host, ui, CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif
        // The page has one origin. Anything else - a link, a dropped file the page failed to
        // catch - must not replace it.
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;

        _bridge = new MessageBridge(json => core.PostWebMessageAsJson(json), this);
        core.WebMessageReceived += OnMessage;

        _meters.Tick += (_, _) => _bridge?.Tick();
        _meters.Start();
        _autosave.Tick += (_, _) => SaveIfDirty();
        _autosave.Start();

        core.Navigate("https://" + Host + "/index.html");
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_bridge is null) return;
        if (!e.Source.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) return;

        var dropped = new List<string>();
        if (e.AdditionalObjects is { } objs)
        {
            foreach (var o in objs)
            {
                if (o is CoreWebView2File f && !string.IsNullOrEmpty(f.Path)) dropped.Add(f.Path);
            }
        }
        _bridge.Handle(e.WebMessageAsJson, dropped);
    }

    void SaveIfDirty()
    {
        if (_bridge is not { Dirty: true }) return;
        try { _bridge.Save(); }
        catch (IOException) { /* next tick retries */ }
        catch (UnauthorizedAccessException) { }
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        _meters.Stop();
        _autosave.Stop();
        try { _bridge?.Shutdown(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void ShowFallback(string text)
    {
        Web.Visibility = Visibility.Collapsed;
        Fallback.Text = text;
        Fallback.Visibility = Visibility.Visible;
    }

    // ---- IHostDialogs ----

    public string? OpenMeasurement() => Open("Import measurement",
        "Frequency response|*.csv;*.txt;*.frd|All files|*.*");

    public string? OpenPreset() => Open("Load preset",
        "Equalizer APO / AutoEq parametric|*.txt|All files|*.*");

    public string? OpenAudio() => Open("Play audio file",
        "Audio|*.wav;*.flac;*.mp3;*.aif;*.aiff;*.m4a|All files|*.*");

    public string? SavePreset()
    {
        var d = new SaveFileDialog
        {
            Title = "Export preset",
            Filter = "Equalizer APO parametric|*.txt",
            FileName = "Kontur.txt",
        };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }

    string? Open(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }
}
