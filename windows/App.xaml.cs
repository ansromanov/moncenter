using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;

namespace MonCenter.Desktop;

public partial class App : Application
{
    private MainWindow? _window;
    private bool _startInTray;
    private readonly Mutex _instanceMutex;

    public App()
    {
        InitializeComponent();
        _startInTray = Environment.GetCommandLineArgs().Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        _instanceMutex = new Mutex(true, "Local\\MonCenter", out var createdNew);
        if (createdNew) return;

        if (!_startInTray)
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                var hwnd = FindWindow(null, "MonCenter");
                if (hwnd != IntPtr.Zero)
                {
                    ShowWindow(hwnd, 9);
                    SetForegroundWindow(hwnd);
                    break;
                }
                Thread.Sleep(100);
            }
        }
        Environment.Exit(0);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow(_startInTray);
        if (!_startInTray)
            _window.Activate();
    }

    internal void ShowMainWindow()
    {
        _startInTray = false;
        _window?.ShowAndActivate();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
