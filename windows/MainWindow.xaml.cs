using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WinRT.Interop;

namespace MonCenter.Desktop;

public sealed partial class MainWindow : Window
{
    private sealed record Mode(string Name, Dictionary<byte, uint> Values);

    private static readonly Mode[] Modes =
    [
        new("FPS", new() { [0x14] = 0x05, [0x10] = 80, [0x12] = 75, [0x87] = 70 }),
        new("RTS/RPG", new() { [0x14] = 0x05, [0x10] = 70, [0x12] = 70, [0x87] = 55 }),
        new("Racing", new() { [0x14] = 0x08, [0x10] = 85, [0x12] = 70, [0x87] = 60 }),
        new("Cinema", new() { [0x14] = 0x03, [0x10] = 50, [0x12] = 80, [0x87] = 40 }),
        new("Reader", new() { [0x14] = 0x03, [0x10] = 35, [0x12] = 60, [0x87] = 50 }),
        new("Night", new() { [0x14] = 0x03, [0x10] = 10, [0x12] = 50, [0x87] = 50 }),
        new("User", new() { [0x14] = 0x0B, [0x10] = 50, [0x12] = 50, [0x87] = 50, [0x16] = 50, [0x18] = 50, [0x1A] = 50 })
    ];

    private static readonly (uint Code, string Label)[] Temperatures =
    [
        (0x03, "4000K"), (0x05, "6500K"), (0x08, "9300K"), (0x0B, "Custom (R/G/B)")
    ];

    private static readonly (uint Code, string Label)[] Inputs =
    [
        (0x0F, "DisplayPort 1"), (0x10, "DisplayPort 2"), (0x11, "HDMI 1"), (0x12, "HDMI 2")
    ];
    private static readonly byte[] PictureCodes = [0x14, 0x10, 0x12, 0x87, 0x16, 0x18, 0x1A];

    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonCenter", "settings.json");
    private readonly Dictionary<byte, uint> _values = new();
    private readonly Dictionary<byte, uint> _pending = new();
    private readonly Dictionary<int, Dictionary<byte, uint>> _saved = new();
    private readonly Dictionary<byte, Slider> _sliders = new();
    private readonly Dictionary<byte, Grid> _sliderRows = new();
    private readonly Dictionary<byte, TextBlock> _sliderValues = new();
    private readonly List<Button> _modeButtons = [];
    private readonly List<Button> _navButtons = [];
    private readonly List<Button> _inputButtons = [];
    private readonly DispatcherQueueTimer _writeTimer;
    private readonly DispatcherQueueTimer _inputTimer;
    private readonly AppWindow _appWindow;
    private const uint TrayMessage = 0x8001;
    private const uint WmContextMenu = 0x007B, WmRButtonUp = 0x0205, WmLeftDoubleClick = 0x0203;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NifMessage = 1, NifIcon = 2, NifTip = 4, NifInfo = 0x10;
    private readonly IntPtr _hwnd;
    private readonly SubclassProc _subclass;
    private MonitorController? _monitor;
    private ComboBox? _temperature;
    private TextBlock? _monitorLabel, _statusLabel, _errorLabel, _modeHeading, _refreshValue, _usageValue, _firmwareValue, _serialValue;
    private Border? _inputPrompt;
    private TextBlock? _inputPromptText;
    private Button? _keepInputButton;
    private int _page, _selectedMode = 6, _previousInput = -1, _inputSeconds;
    private bool _updating, _writing, _refreshing, _startInTray, _quitting;

    public MainWindow(bool startInTray)
    {
        InitializeComponent();
        Root.RequestedTheme = ElementTheme.Dark;
        _startInTray = startInTray;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow.Resize(new global::Windows.Graphics.SizeInt32(1180, 760));
        _appWindow.Title = "MonCenter";
        _appWindow.Closing += (_, args) =>
        {
            if (!_quitting)
            {
                args.Cancel = true;
                _appWindow.Hide();
            }
        };
        _subclass = WindowSubclass;
        SetWindowSubclass(_hwnd, _subclass, new UIntPtr(1), IntPtr.Zero);
        _writeTimer = DispatcherQueue.CreateTimer();
        _writeTimer.Interval = TimeSpan.FromMilliseconds(100);
        _writeTimer.IsRepeating = false;
        _writeTimer.Tick += async (_, _) => await FlushWritesAsync();
        _inputTimer = DispatcherQueue.CreateTimer();
        _inputTimer.Interval = TimeSpan.FromSeconds(1);
        _inputTimer.Tick += (_, _) => UpdateInputCountdown();
        LoadSettings();
        BuildInterface();
        AddTrayIcon();
        RegisterModeHotkeys();
        if (_startInTray)
            _appWindow.Hide();
        UpdateControls();
        _ = RefreshMonitorAsync();
        Closed += OnClosed;
    }

    public void ShowAndActivate()
    {
        var appWindow = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd));
        appWindow.Show();
        Activate();
    }

    private void BuildInterface()
    {
        Root.Background = Brush("PageBackgroundBrush");
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(BuildSidebar());
        var content = new Grid();
        content.Children.Add(BuildPicturePage());
        content.Children.Add(BuildInputPage());
        content.Children.Add(BuildInfoPage());
        Grid.SetColumn(content, 1);
        layout.Children.Add(content);
        Root.Children.Add(layout);
        ShowPage(0);
        foreach (var pair in _saved.TryGetValue(_selectedMode, out var saved) ? saved : Modes[_selectedMode].Values)
            _values[pair.Key] = pair.Value;
        UpdateModeButtons();
        UpdateControls();
    }

    private UIElement BuildSidebar()
    {
        var sidebar = new Grid { Background = Brush("SidebarBrush"), Padding = new Thickness(20, 24, 16, 16) };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var brand = new StackPanel { Spacing = 1, Margin = new Thickness(0, 0, 0, 26) };
        brand.Children.Add(Text("MONCENTER", 24, true, "MainTextBrush", italic: true));
        brand.Children.Add(Text("—  Monitor Control  —", 12, true, "MainTextBrush"));
        sidebar.Children.Add(brand);
        var monitorCard = new Border
        {
            Background = Brush("PanelHeaderBrush"),
            BorderBrush = Brush("LineBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 22),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 }
        };
        var monitorStatus = (StackPanel)monitorCard.Child;
        monitorStatus.Children.Add(Text("●", 13, true, "AccentBrush"));
        monitorStatus.Children.Add(_monitorLabel = Text("Starting MonCenter…", 12, false, "MainTextBrush"));
        Grid.SetRow(monitorCard, 1);
        sidebar.Children.Add(monitorCard);
        var nav = new StackPanel { Spacing = 4 };
        nav.Children.Add(NavButton("☼", "Picture", 0));
        nav.Children.Add(NavButton("◫", "Input & Audio", 1));
        nav.Children.Add(NavButton("ⓘ", "Device Info", 2));
        Grid.SetRow(nav, 2);
        sidebar.Children.Add(nav);
        _statusLabel = Text("Ready", 11, false, "DimTextBrush");
        Grid.SetRow(_statusLabel, 3);
        sidebar.Children.Add(_statusLabel);
        var refresh = NavButton("⟳", "Re-read monitor", -1);
        refresh.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(refresh, 4);
        sidebar.Children.Add(refresh);
        return sidebar;
    }

    private Button NavButton(string glyph, string label, int page)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        content.Children.Add(Text(glyph, 18, false, "MainTextBrush"));
        content.Children.Add(Text(label, 14, false, "MainTextBrush"));
        var button = new Button
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = page == _page && page >= 0 ? Brush("AccentDarkBrush") : new SolidColorBrush(Colors.Transparent),
            Padding = new Thickness(14, 10, 10, 10),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        button.Click += async (_, _) =>
        {
            if (page == -1) await RefreshMonitorAsync();
            else ShowPage(page);
        };
        if (page >= 0) _navButtons.Add(button);
        return button;
    }

    private UIElement BuildPicturePage()
    {
        var page = Page("Picture Modes");
        page.Children.Add(Text("Select Mode", 14, true, "MainTextBrush"));
        var modes = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 8) };
        for (var i = 0; i < Modes.Length; i++)
        {
            modes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var index = i;
            var button = new Button
            {
                Content = new StackPanel
                {
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        Text(new[] { "◎", "▤", "⚑", "▱", "⌁", "☾", "♙" }[i], 23, false, "MainTextBrush"),
                        Text(Modes[i].Name.ToUpperInvariant(), 11, false, "MainTextBrush")
                    }
                },
                Height = 84,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Background = Brush("PanelBrush"),
                BorderBrush = Brush("LineBrush"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = i
            };
            button.Click += (_, _) => SelectMode(index);
            _modeButtons.Add(button);
            Grid.SetColumn(button, i);
            modes.Children.Add(button);
        }
        page.Children.Add(modes);
        var modeRow = new Grid { Margin = new Thickness(0, 3, 0, 6) };
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _modeHeading = Text("User mode settings", 16, true, "MainTextBrush");
        modeRow.Children.Add(_modeHeading);
        var reset = ActionButton("Reset");
        reset.Click += (_, _) => ResetMode();
        Grid.SetColumn(reset, 1);
        modeRow.Children.Add(reset);
        var save = ActionButton("Save");
        save.Margin = new Thickness(8, 0, 0, 0);
        save.Click += (_, _) => SaveMode();
        Grid.SetColumn(save, 2);
        modeRow.Children.Add(save);
        page.Children.Add(modeRow);

        var twoCards = new Grid { ColumnSpacing = 12, VerticalAlignment = VerticalAlignment.Top };
        twoCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        twoCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var image = Card("Image");
        AddSlider(image, "Brightness", 0x10);
        AddSlider(image, "Contrast", 0x12);
        AddSlider(image, "Sharpness", 0x87);
        var color = Card("Color");
        var tempRow = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 2, 0, 12) };
        tempRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        tempRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tempRow.Children.Add(Text("Color Temp.", 13, false, "MainTextBrush"));
        _temperature = new ComboBox { ItemsSource = Temperatures.Select(t => t.Label).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
        _temperature.SelectionChanged += (_, _) =>
        {
            if (!_updating && _temperature.SelectedIndex >= 0)
            {
                QueueWrite(0x14, Temperatures[_temperature.SelectedIndex].Code);
                UpdateControls();
            }
        };
        Grid.SetColumn(_temperature, 1);
        tempRow.Children.Add(_temperature);
        ((StackPanel)color.Tag).Children.Add(tempRow);
        AddSlider(color, "R", 0x16);
        AddSlider(color, "G", 0x18);
        AddSlider(color, "B", 0x1A);
        Grid.SetColumn(color, 1);
        twoCards.Children.Add(image);
        twoCards.Children.Add(color);
        page.Children.Add(twoCards);
        return page;
    }

    private UIElement BuildInputPage()
    {
        var page = Page("Input & Audio");
        page.Children.Add(Text("Input Source", 15, true, "MainTextBrush"));
        var inputRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 8, 0, 10) };
        foreach (var input in Inputs)
        {
            var item = input;
            var button = ActionButton(item.Label, wide: true);
            button.Tag = item.Code;
            _inputButtons.Add(button);
            button.Click += async (_, _) => await SwitchInputAsync(item.Code);
            inputRow.Children.Add(button);
        }
        page.Children.Add(inputRow);
        page.Children.Add(Text("If the new input has no picture, MonCenter switches back after 10 seconds unless you press Keep.", 12, false, "DimTextBrush"));
        var audio = Card("Audio");
        audio.MaxWidth = 600;
        AddSlider(audio, "Volume", 0x62);
        var muteRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        muteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        muteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        muteRow.Children.Add(Text("Mute", 13, false, "MainTextBrush"));
        var mute = ActionButton("Toggle");
        mute.Click += (_, _) => QueueWrite(0x8D, Value(0x8D) == 1 ? 2u : 1u);
        Grid.SetColumn(mute, 1);
        muteRow.Children.Add(mute);
        ((StackPanel)audio.Tag).Children.Add(muteRow);
        page.Children.Add(audio);
        _inputPromptText = Text("", 13, false, "MainTextBrush");
        _keepInputButton = ActionButton("Keep this input");
        _keepInputButton.Click += (_, _) => FinishInputCheck(keep: true);
        var promptContent = new StackPanel { Spacing = 10 };
        promptContent.Children.Add(_inputPromptText);
        promptContent.Children.Add(_keepInputButton);
        _inputPrompt = new Border
        {
            Background = Brush("PanelHeaderBrush"),
            BorderBrush = Brush("AccentBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = promptContent
        };
        page.Children.Add(_inputPrompt);
        return page;
    }

    private UIElement BuildInfoPage()
    {
        var page = Page("Device Info");
        var card = Card("Monitor");
        card.MaxWidth = 620;
        AddInfoRow(card, "Serial", out _serialValue);
        AddInfoRow(card, "Firmware", out _firmwareValue);
        AddInfoRow(card, "Refresh rate", out _refreshValue);
        AddInfoRow(card, "Usage time", out _usageValue);
        AddInfoRow(card, "Control", out var control);
        control.Text = "DDC/CI via Windows";
        page.Children.Add(card);
        _errorLabel = Text("", 12, false, "MainTextBrush");
        _errorLabel.Foreground = Brush("MainTextBrush");
        _errorLabel.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(_errorLabel);
        return page;
    }

    private StackPanel Page(string title)
    {
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(30, 26, 30, 30), Visibility = Visibility.Collapsed };
        panel.Children.Add(Text(title, 24, true, "MainTextBrush"));
        return panel;
    }

    private Border Card(string title)
    {
        var content = new StackPanel { Spacing = 15, Padding = new Thickness(20, 18, 20, 20) };
        var titleBar = new Border
        {
            Background = Brush("PanelHeaderBrush"),
            Padding = new Thickness(20, 13, 20, 13),
            Child = Text(title, 15, true, "MainTextBrush")
        };
        var body = new StackPanel { Spacing = 13, Padding = new Thickness(20, 18, 20, 20) };
        var outer = new Border
        {
            Background = Brush("PanelBrush"),
            BorderBrush = new SolidColorBrush(ColorFromHex("#222226")),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 0, Children = { titleBar, body } }
        };
        outer.Tag = body;
        return outer;
    }

    private void AddSlider(Border card, string label, byte code)
    {
        var body = (StackPanel)card.Tag;
        var row = new Grid { ColumnSpacing = 12, Opacity = code is 0x16 or 0x18 or 0x1A ? 0.55 : 1 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.Children.Add(Text(label, 13, false, "MainTextBrush"));
        var slider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1, SmallChange = 1, LargeChange = 5, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            if (_updating || _monitor is null) return;
            var value = (uint)Math.Round(e.NewValue);
            _values[code] = value;
            _sliderValues[code].Text = value.ToString();
            QueueWrite(code, value);
        };
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);
        var valueText = Text("—", 13, false, "MainTextBrush");
        valueText.HorizontalTextAlignment = TextAlignment.Right;
        Grid.SetColumn(valueText, 2);
        row.Children.Add(valueText);
        _sliders[code] = slider;
        _sliderRows[code] = row;
        _sliderValues[code] = valueText;
        body.Children.Add(row);
    }

    private static void AddInfoRow(Border card, string label, out TextBlock value)
    {
        var body = (StackPanel)card.Tag;
        var row = new Grid { ColumnSpacing = 30 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Text(label, 13, false, "DimTextBrush"));
        value = Text("—", 13, false, "MainTextBrush");
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        body.Children.Add(row);
    }

    private Button ActionButton(string label, bool wide = false) => new()
    {
        Content = label,
        MinWidth = wide ? 130 : 78,
        Padding = new Thickness(12, 7, 12, 7),
        Background = Brush("PanelBrush"),
        BorderBrush = Brush("LineBrush"),
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Left
    };

    private static TextBlock Text(string text, double size, bool bold, string brush, bool italic = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        FontStyle = italic ? global::Windows.UI.Text.FontStyle.Italic : global::Windows.UI.Text.FontStyle.Normal,
        Foreground = Brush(brush),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static SolidColorBrush Brush(string key) => (SolidColorBrush)Application.Current.Resources[key];
    private static global::Windows.UI.Color ColorFromHex(string hex) => ColorHelper.FromArgb(255,
        Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));

    private void ShowPage(int page)
    {
        _page = page;
        var content = (Grid)((Grid)Root.Children[0]).Children[1];
        for (var i = 0; i < content.Children.Count; i++)
            content.Children[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
        if (_modeButtons.Count > 0) UpdateModeButtons();
        for (var i = 0; i < _navButtons.Count; i++)
            _navButtons[i].Background = Brush(i == page ? "AccentDarkBrush" : "SidebarBrush");
    }

    private void UpdateModeButtons()
    {
        for (var i = 0; i < _modeButtons.Count; i++)
        {
            var selected = i == _selectedMode;
            _modeButtons[i].BorderBrush = Brush(selected ? "AccentBrush" : "LineBrush");
            _modeButtons[i].Background = Brush(selected ? "AccentDarkBrush" : "PanelBrush");
        }
        if (_modeHeading is not null) _modeHeading.Text = $"{Modes[_selectedMode].Name} mode settings";
    }

    private void SelectMode(int index)
    {
        if (index < 0 || index >= Modes.Length) return;
        _selectedMode = index;
        PersistSettings();
        UpdateModeButtons();
        ShowModePopup(Modes[index].Name);
        var values = _saved.TryGetValue(index, out var saved) ? saved : Modes[index].Values;
        foreach (var pair in values)
        {
            QueueWrite(pair.Key, pair.Value);
        }
        UpdateControls();
    }

    private void SaveMode()
    {
        _saved[_selectedMode] = PictureCodes.Where(_values.ContainsKey).ToDictionary(code => code, code => _values[code]);
        PersistSettings();
        ShowToast($"{Modes[_selectedMode].Name} mode saved");
    }

    private void ResetMode()
    {
        _saved.Remove(_selectedMode);
        PersistSettings();
        foreach (var pair in Modes[_selectedMode].Values)
        {
            QueueWrite(pair.Key, pair.Value);
        }
        UpdateControls();
        ShowToast($"{Modes[_selectedMode].Name} mode reset");
    }

    private void QueueWrite(byte code, uint value)
    {
        if (_monitor is null || !_values.ContainsKey(code)) return;
        _values[code] = value;
        _pending[code] = value;
        _writeTimer.Stop();
        _writeTimer.Start();
    }

    private async Task FlushWritesAsync()
    {
        if (_writing || _monitor is null || _pending.Count == 0) return;
        _writing = true;
        var batch = new Dictionary<byte, uint>(_pending);
        _pending.Clear();
        try
        {
            string? error = null;
            foreach (var pair in batch)
            {
                var written = await _monitor.WriteAsync(pair.Key, pair.Value);
                // Keep the original connection for input changes and their safety countdown.
                if (!written && pair.Key != 0x60 && _previousInput < 0 && !_quitting)
                {
                    var replacement = await MonitorController.OpenFirstAsync();
                    if (replacement is not null)
                    {
                        if (!_quitting && replacement.Name == _monitor.Name)
                        {
                            _monitor.Dispose();
                            _monitor = replacement;
                            written = await _monitor.WriteAsync(pair.Key, pair.Value);
                        }
                        else replacement.Dispose();
                    }
                }

                if (pair.Key == 0x60)
                {
                    if (!written) error = "Could not change the monitor input.";
                    continue;
                }

                var actual = await _monitor.ReadValueAsync(pair.Key);
                if (!_pending.ContainsKey(pair.Key))
                {
                    if (actual is { } value) _values[pair.Key] = value;
                    else _values.Remove(pair.Key);
                }
                if (!written || actual != pair.Value)
                    error = $"Could not confirm VCP {pair.Key:X2}. Use Re-read monitor to refresh.";
            }
            UpdateControls();
            _errorLabel!.Text = error ?? "";
            _statusLabel!.Text = error ?? "Monitor ready";
        }
        catch (Exception ex) { SetError(ex.Message); }
        finally
        {
            _writing = false;
            if (_pending.Count > 0) _writeTimer.Start();
        }
    }

    private async Task RefreshMonitorAsync()
    {
        if (_refreshing || _writing || _pending.Count > 0 || _previousInput >= 0) return;
        _refreshing = true;
        try
        {
            _monitor?.Dispose();
            _monitor = null;
            _monitorLabel!.Text = "Looking for a DDC/CI monitor…";
            _statusLabel!.Text = "";
            _errorLabel!.Text = "";
            _values.Clear();
            UpdateControls();
            var connection = await MonitorController.OpenResponsiveAsync();
            if (_quitting)
            {
                connection?.Controller.Dispose();
                return;
            }
            if (connection is null)
            {
                _monitorLabel.Text = "No DDC/CI response";
                SetError("Check the monitor's DDC/CI setting, then use Re-read monitor.");
                return;
            }
            _monitor = connection.Controller;
            _monitorLabel.Text = connection.Snapshot.Name;
            foreach (var pair in connection.Snapshot.Values) _values[pair.Key] = pair.Value;
            UpdateControls();
            await UpdateDeviceInfoAsync(connection.Snapshot);
            _statusLabel.Text = "Monitor ready";
        }
        catch (Exception ex)
        {
            _monitorLabel!.Text = "Monitor unavailable";
            SetError(ex.Message);
        }
        finally { _refreshing = false; }
    }

    private void UpdateControls()
    {
        _updating = true;
        foreach (var pair in _sliders)
        {
            pair.Value.IsEnabled = _values.ContainsKey(pair.Key);
            _sliderValues[pair.Key].Text = "—";
            if (_values.TryGetValue(pair.Key, out var value))
            {
                pair.Value.Value = Math.Clamp(value, 0, 100);
                _sliderValues[pair.Key].Text = value.ToString();
            }
        }
        if (_temperature is not null)
        {
            var index = Array.FindIndex(Temperatures, item => item.Code == Value(0x14));
            _temperature.IsEnabled = _values.ContainsKey(0x14);
            _temperature.SelectedIndex = index;
        }
        var rgbEnabled = Value(0x14) == 0x0B;
        foreach (var code in new byte[] { 0x16, 0x18, 0x1A })
            if (_sliders.TryGetValue(code, out var slider))
            {
                slider.IsEnabled = rgbEnabled && _values.ContainsKey(code);
                _sliderRows[code].Opacity = slider.IsEnabled ? 1 : 0.5;
            }
        foreach (var button in _inputButtons)
        {
            var selected = Value(0x60) == (uint)button.Tag;
            button.Background = Brush(selected ? "AccentDarkBrush" : "PanelBrush");
            button.BorderBrush = Brush(selected ? "AccentBrush" : "LineBrush");
            button.IsEnabled = _values.ContainsKey(0x60);
        }
        _updating = false;
    }

    private async Task UpdateDeviceInfoAsync(MonitorSnapshot snapshot)
    {
        _serialValue!.Text = await Task.Run(() => ReadEdidSerial(_monitor?.Name)) ?? "—";
        if (snapshot.Values.TryGetValue(0xC9, out var fw))
            _firmwareValue!.Text = $"{(fw >> 8) & 0xFF}.{fw & 0xFF}";
        _refreshValue!.Text = snapshot.Values.TryGetValue(0xAE, out var refresh) ? $"{refresh / 100.0:F2} Hz" : "—";
        _usageValue!.Text = snapshot.Values.TryGetValue(0xC0, out var usage) ? $"{usage} h" : "—";
    }

    private Task SwitchInputAsync(uint code)
    {
        if (!_values.TryGetValue(0x60, out var current) || current == code) return Task.CompletedTask;
        _previousInput = (int)current;
        QueueWrite(0x60, code);
        UpdateControls();
        _inputSeconds = 10;
        _inputPromptText!.Text = $"Switching back to {InputName((uint)_previousInput)} in {_inputSeconds} s.";
        _inputPrompt!.Visibility = Visibility.Visible;
        _inputTimer.Start();
        return Task.CompletedTask;
    }

    private void UpdateInputCountdown()
    {
        _inputSeconds--;
        if (_inputSeconds <= 0)
        {
            FinishInputCheck(keep: false);
            return;
        }
        _inputPromptText!.Text = $"Switching back to {InputName((uint)_previousInput)} in {_inputSeconds} s.";
    }

    private void FinishInputCheck(bool keep)
    {
        _inputTimer.Stop();
        if (!keep && _previousInput >= 0)
        {
            QueueWrite(0x60, (uint)_previousInput);
            UpdateControls();
        }
        _previousInput = -1;
        _inputPrompt!.Visibility = Visibility.Collapsed;
    }

    private static string InputName(uint code) => Inputs.FirstOrDefault(x => x.Code == code).Label ?? "the previous input";
    private uint Value(byte code) => _values.TryGetValue(code, out var value) ? value : 0;

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            var root = document.RootElement;
            if (root.TryGetProperty("mode", out var mode)) _selectedMode = Math.Clamp(mode.GetInt32(), 0, Modes.Length - 1);
            if (root.TryGetProperty("presets", out var presets))
                foreach (var item in presets.EnumerateObject())
                {
                    if (!int.TryParse(item.Name, out var index) || index < 0 || index >= Modes.Length) continue;
                    var values = new Dictionary<byte, uint>();
                    foreach (var value in item.Value.EnumerateObject())
                        if (byte.TryParse(value.Name, System.Globalization.NumberStyles.HexNumber, null, out var code)
                            && value.Value.TryGetUInt32(out var number))
                            values[code] = number;
                    _saved[index] = values;
                }
        }
        catch { _saved.Clear(); }
    }

    private void PersistSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var document = new
            {
                mode = _selectedMode,
                presets = _saved.ToDictionary(pair => pair.Key.ToString(), pair =>
                    pair.Value.ToDictionary(value => value.Key.ToString("X2"), value => value.Value))
            };
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(document));
        }
        catch (Exception ex) { SetError($"Could not save settings: {ex.Message}"); }
    }

    private void SetError(string message)
    {
        if (_errorLabel is not null) _errorLabel.Text = message;
        if (_statusLabel is not null) _statusLabel.Text = message;
    }

    private void ShowToast(string message)
    {
        _statusLabel!.Text = message;
    }

    private void ShowModePopup(string name)
    {
        ShowToast($"{name} mode");
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = _hwnd,
            Id = 1,
            Flags = NifInfo,
            Tip = "",
            Info = $"{name} mode selected.",
            TimeoutOrVersion = 1800,
            InfoTitle = "MonCenter",
            InfoFlags = 1
        };
        Shell_NotifyIcon(NimModify, ref data);
    }

    private void AddTrayIcon()
    {
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = _hwnd,
            Id = 1,
            Flags = NifMessage | NifIcon | NifTip,
            CallbackMessage = TrayMessage,
            Icon = LoadIcon(IntPtr.Zero, new IntPtr(32512)),
            Tip = "MonCenter"
        };
        Shell_NotifyIcon(NimAdd, ref data);
    }

    private void ShowTrayMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, 100, "Open MonCenter");
        AppendMenu(menu, 0x0800, 0, null);
        for (var i = 0; i < Modes.Length; i++)
            AppendMenu(menu, i == _selectedMode ? 0x0008u : 0u, (uint)(110 + i), $"{Modes[i].Name} mode\tWin+Alt+{i + 1}");
        AppendMenu(menu, 0x0800, 0, null);
        AppendMenu(menu, IsAutostartEnabled() ? 0x0008u : 0u, 200, "Start at login");
        AppendMenu(menu, 0, 201, "Quit");
        GetCursorPos(out var point);
        SetForegroundWindow(_hwnd);
        var selected = TrackPopupMenu(menu, 0x0100 | 0x0002, point.X, point.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        switch (selected)
        {
            case 100: ShowAndActivate(); break;
            case >= 110 and < 117: SelectMode((int)selected - 110); break;
            case 200: SetAutostart(!IsAutostartEnabled()); break;
            case 201: Quit(); break;
        }
    }

    private void RegisterModeHotkeys()
    {
        for (var i = 0; i < Modes.Length; i++)
            RegisterHotKey(_hwnd, i + 1, 0x0001 | 0x0008, (uint)('1' + i));
    }

    private IntPtr WindowSubclass(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        if (message == TrayMessage)
        {
            var trayEvent = unchecked((uint)lParam.ToInt64());
            if (trayEvent == WmLeftDoubleClick) ShowAndActivate();
            else if (trayEvent is WmRButtonUp or WmContextMenu) ShowTrayMenu();
            return IntPtr.Zero;
        }
        if (message == 0x0312)
        {
            var index = wParam.ToUInt32() - 1;
            if (index < Modes.Length) SelectMode((int)index);
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private static bool IsAutostartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        return key?.GetValue("MonCenter") is string;
    }

    private static string? ReadEdidSerial(string? monitorName)
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY");
        if (root is null) return null;
        var matches = new List<(string? Name, string? Serial)>();
        foreach (var model in root.GetSubKeyNames())
        using (var modelKey = root.OpenSubKey(model))
        {
            if (modelKey is null) continue;
            foreach (var instance in modelKey.GetSubKeyNames())
            using (var parameters = modelKey.OpenSubKey(instance + @"\Device Parameters"))
            {
                if (parameters?.GetValue("EDID") is not byte[] edid || edid.Length < 128) continue;
                var name = EdidDescriptor(edid, 0xFC);
                var serial = EdidDescriptor(edid, 0xFF);
                if (string.IsNullOrWhiteSpace(serial))
                {
                    var numeric = BitConverter.ToUInt32(edid, 12);
                    if (numeric != 0) serial = numeric.ToString();
                }
                if (!string.IsNullOrWhiteSpace(serial)) matches.Add((name, serial));
            }
        }
        var matching = matches.FirstOrDefault(entry =>
            !string.IsNullOrWhiteSpace(monitorName) && !string.IsNullOrWhiteSpace(entry.Name)
            && (monitorName.Contains(entry.Name, StringComparison.OrdinalIgnoreCase)
                || entry.Name.Contains(monitorName, StringComparison.OrdinalIgnoreCase)));
        return matching.Serial ?? (matches.Count == 1 ? matches[0].Serial : null);
    }

    private static string? EdidDescriptor(byte[] edid, byte tag)
    {
        for (var offset = 54; offset <= 108; offset += 18)
            if (edid[offset] == 0 && edid[offset + 1] == 0 && edid[offset + 2] == 0 && edid[offset + 3] == tag)
            {
                var value = System.Text.Encoding.ASCII.GetString(edid, offset + 5, 13)
                    .Replace("\0", "").Trim(' ', '\r', '\n');
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        return null;
    }

    private void SetAutostart(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)
            ?? Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled) key.SetValue("MonCenter", $"\"{Environment.ProcessPath}\" --tray");
        else key.DeleteValue("MonCenter", throwOnMissingValue: false);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _writeTimer.Stop();
        _inputTimer.Stop();
        for (var i = 1; i <= Modes.Length; i++) UnregisterHotKey(_hwnd, i);
        RemoveWindowSubclass(_hwnd, _subclass, new UIntPtr(1));
        var data = new NotifyIconData { Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = _hwnd, Id = 1, Tip = "", Info = "", InfoTitle = "" };
        Shell_NotifyIcon(NimDelete, ref data);
        _monitor?.Dispose();
    }

    private async void Quit()
    {
        _inputTimer.Stop();
        if (_previousInput >= 0 && _monitor is not null)
        {
            var previous = (uint)_previousInput;
            _previousInput = -1;
            try
            {
                if (!await _monitor.WriteAsync(0x60, previous))
                    SetError("Could not restore the previous monitor input.");
            }
            catch (Exception ex) { SetError(ex.Message); }
        }
        _quitting = true;
        Close();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIcon;
    }

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr id, IntPtr data);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr id);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string? text);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }
}
