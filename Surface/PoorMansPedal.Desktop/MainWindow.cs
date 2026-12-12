using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PoorMansPedal.Host;
using PoorMansPedal.Services;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;
using PoorMansPedal.Surface.Server;

namespace PoorMansPedal.Desktop;

public sealed class MainWindow : Window
{
    private const double InterfaceScale = 0.8;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _devices = new() { Text = "Waiting for phones", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _access = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _backends = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _diagnostic = new() { TextWrapping = TextWrapping.Wrap };
    private readonly IndicatorLight _serverLight = new();
    private readonly IndicatorLight _phoneLight = new();
    private readonly TextBlock _serverIndicator = new() { Text = "SERVER OFF" };
    private readonly TextBlock _phoneIndicator = new() { Text = "PHONE OFFLINE" };
    private readonly SevenSegmentDisplay _phoneCount = new();
    private static readonly int[] PressGuardPresets = [0, 5, 10, 20, 50, 100];
    private readonly ComboBox _layout = new() { ItemsSource = new[] { "Two buttons", "Four buttons", "Touchpad" }, SelectedIndex = 1 };
    private readonly CheckBox _vibration = new() { Content = "Vibrate while pressed" };
    private readonly ComboBox _pressGuard = new() { ItemsSource = new[] { "Off (0 ms)", "5 ms", "10 ms", "20 ms", "50 ms", "100 ms" }, SelectedIndex = 2 };
    private readonly Button _save = new() { Content = "Save and send", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly UniformGrid _editors = new() { Columns = 2 };
    private readonly UniformGrid _preview = new() { Columns = 2, Width = 420, Height = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly List<Border> _previewPads = [];
    private readonly List<RegionEditor> _regions = [];
    private readonly TouchpadEditor _touchpad = new();
    private readonly object _feedbackLock = new();
    private readonly TouchFeedback _feedback = new();
    private readonly Dictionary<string, long> _flashUntil = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private HashSet<string> _pressedRegions = new(StringComparer.Ordinal);
    private static readonly IBrush PadBrush = Brush.Parse("#0a0a0a");
    private static readonly IBrush PressedPadBrush = Brush.Parse("#c68d45");
    private SurfaceHost? _host;
    private SurfaceControls? _controls;
    private ActionResolver? _actions;
    private PreviewInput? _previewInput;
    private sealed record PreviewPointer(byte Id, Control Pad, ScreenDefinition Screen, NormalizedRect Rect);
    private readonly Dictionary<IPointer, PreviewPointer> _previewPointers = new();
    private bool _closing;
    private bool _saving;

    public MainWindow()
    {
        Title = "Poor Man's Pedal";
        Width = 1100;
        Height = 800;
        MinWidth = 540;
        MinHeight = 450;
        Background = Brushes.Black;

        var root = new StackPanel { Margin = new Thickness(22), Spacing = 14 };
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(new TextBlock
        {
            Text = "Poor Man's Pedal",
            FontSize = 46,
            FontWeight = FontWeight.Bold,
            FontFamily = new FontFamily("avares://PoorMansPedal.Desktop/Assets/caveat.ttf#Caveat"),
        });
        var indicators = new WrapPanel { Orientation = Orientation.Horizontal };
        indicators.Children.Add(Indicator(_serverLight, _serverIndicator));
        indicators.Children.Add(Indicator(_phoneLight, _phoneIndicator));
        header.Children.Add(indicators);
        header.Children.Add(_status);
        root.Children.Add(header);
        root.Children.Add(_warning);
        root.Children.Add(_diagnostic);

        var controls = new StackPanel { Spacing = 10 };
        controls.Children.Add(Heading("Surface"));
        controls.Children.Add(new TextBlock { Text = "Layout", Foreground = Brush.Parse("#d9c7ab") });
        controls.Children.Add(_layout);
        controls.Children.Add(Heading("Actions"));
        controls.Children.Add(_editors);
        controls.Children.Add(_touchpad.View);
        _save.Background = Brush.Parse("#684728");
        _save.BorderBrush = Brush.Parse("#c5a16d");
        _save.Padding = new Thickness(18, 10);
        controls.Children.Add(_save);

        var preview = new StackPanel { Spacing = 8 };
        preview.Children.Add(Heading("Phone preview"));
        preview.Children.Add(new TextBlock
        {
            Text = "Click, hold or drag here to test saved actions without a phone. Select Save and send after editing.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush.Parse("#bcbcbc"),
        });
        _preview.Width = double.NaN;
        _preview.Height = 135;
        _preview.HorizontalAlignment = HorizontalAlignment.Stretch;
        preview.Children.Add(new Border
        {
            Background = WoodBrush("wood-light.png", 160, 130),
            BorderBrush = Brush.Parse("#888888"),
            BorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(8),
            Child = _preview,
        });

        var devices = new StackPanel { Spacing = 8 };
        devices.Children.Add(Heading("Devices"));
        var deviceMeter = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        deviceMeter.Children.Add(new Border
        {
            Background = Brush.Parse("#c1d0ad"),
            BorderBrush = Brush.Parse("#687862"),
            BorderThickness = new Thickness(3),
            Padding = new Thickness(7, 4),
            Child = _phoneCount,
        });
        deviceMeter.Children.Add(new TextBlock
        {
            Text = "CONNECTED\nPHONES",
            FontSize = 11,
            Foreground = Brush.Parse("#d9c7ab"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        devices.Children.Add(deviceMeter);
        devices.Children.Add(_devices);
        devices.Children.Add(_access);
        devices.Children.Add(_backends);
        var setup = new StackPanel { Spacing = 8 };
        setup.Children.Add(Heading("Setup"));
        setup.Children.Add(_vibration);
        setup.Children.Add(new TextBlock { Text = "Press guard", Foreground = Brush.Parse("#d9c7ab") });
        setup.Children.Add(_pressGuard);
        var aside = new StackPanel { Spacing = 10 };
        aside.Children.Add(WoodFrame(preview));
        aside.Children.Add(WoodFrame(devices));
        aside.Children.Add(WoodFrame(setup));

        var workspace = new Grid { ColumnDefinitions = new ColumnDefinitions("*,350"), ColumnSpacing = 16, RowSpacing = 16 };
        Border controlsFrame = WoodFrame(controls);
        workspace.Children.Add(controlsFrame);
        workspace.Children.Add(aside);
        Grid.SetColumn(aside, 1);
        SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width / InterfaceScale < 850;
            workspace.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,350");
            workspace.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
            Grid.SetColumn(aside, narrow ? 0 : 1);
            Grid.SetRow(aside, narrow ? 1 : 0);
            _editors.Columns = narrow ? 1 : 2;
        };
        root.Children.Add(workspace);
        Content = new LayoutTransformControl
        {
            LayoutTransform = new ScaleTransform(InterfaceScale, InterfaceScale),
            Child = new ScrollViewer { Content = root, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };

        string[] ids = ["kick", "snare", "hat", "clap"];
        for (int i = 0; i < ids.Length; i++)
        {
            var editor = new RegionEditor(ids[i], i + 1);
            _regions.Add(editor);
            _editors.Children.Add(editor.View);
            var label = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var pad = new Border
            {
                Margin = new Thickness(3),
                Background = PadBrush,
                Child = label,
            };
            _previewPads.Add(pad);
            _preview.Children.Add(pad);
            pad.PointerPressed += OnPreviewPressed;
            pad.PointerMoved += OnPreviewMoved;
            pad.PointerReleased += OnPreviewReleased;
            pad.PointerCaptureLost += (_, e) =>
            {
                if (_previewPointers.ContainsKey(e.Pointer))
                    CancelPreview();
            };
            editor.Changed += UpdateRegionVisibility;
        }

        _layout.SelectionChanged += (_, _) => UpdateRegionVisibility();
        _save.Click += async (_, _) => await SaveAsync();
        _feedbackTimer.Tick += (_, _) => RefreshFeedback();
        Opened += (_, _) => StartServer();
        Closing += OnClosing;
        Deactivated += (_, _) => CancelPreview();
        SetEnabled(false);
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 19,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush.Parse("#f7f7f7"),
    };

    private static Control Indicator(IndicatorLight light, TextBlock label)
    {
        label.FontSize = 11;
        label.Foreground = Brush.Parse("#d9c7ab");
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 0, 20, 0),
        };
        row.Children.Add(light);
        row.Children.Add(label);
        return row;
    }

    private static IBrush WoodBrush(string name, double width, double height)
    {
        using Stream stream = AssetLoader.Open(new Uri($"avares://PoorMansPedal.Desktop/Assets/{name}"));
        return new ImageBrush(new Bitmap(stream))
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0, 0, width, height, RelativeUnit.Absolute),
        };
    }

    private static Border WoodFrame(Control content) => new()
    {
        Background = WoodBrush("wood-light.png", 320, 260),
        BorderBrush = Brush.Parse("#d5c9b3"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(11),
        Child = new Border
        {
            Background = Brush.Parse("#141716"),
            Padding = new Thickness(16),
            Child = content,
        },
    };

    private void StartServer()
    {
        try
        {
            AppSettings settings = SettingsManager.Load();
            if (string.IsNullOrWhiteSpace(settings.SurfaceAccessCode))
            {
                settings.SurfaceAccessCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                SettingsManager.SaveOrThrow(settings);
            }

            var profile = KeyboardProfileLoader.Resolve(null, settings);
            IKeyboardBackend keyboard = OperatingSystem.IsWindows()
                ? new KeyboardEmulator()
                : KeyboardBackendFactory.Create(KeyboardBackendKind.Auto, "Poor Man's Pedal",
                    KeyboardBackendFactory.DefaultTapHoldMs, Log);
            IMidiBackend midi = MidiBackendFactory.Create(MidiBackendKind.Auto, "Poor Man's Pedal", Log);
            _actions = new ActionResolver(profile, keyboard, midi);
            var options = new SurfaceServerOptions
            {
                Port = settings.SurfacePort,
                DiscoveryPort = 27301,
                ServerName = Environment.MachineName,
                AccessCode = settings.SurfaceAccessCode,
                VibrateWhilePressed = profile.VibrateWhilePressed,
                EnableDiscovery = true,
                EnableAdbTunnel = true,
            };
            _host = new SurfaceHost(options, Log);
            _host.Screen = ScreenLoader.Load(settings.ScreenPath, Log);
            _controls = new SurfaceControls(_host, _actions, profile,
                KeyboardProfileLoader.ResolveExistingPath(null, settings) ?? KeyboardProfileLoader.DefaultPath,
                customScreen: _host.Screen is not null);
            if (!_controls.CustomScreen)
                _host.Screen = _controls.CreateScreen(profile);
            _host.RegionTouched += _actions.Handle;
            if (!_controls.CustomScreen)
                _host.TouchSampleReceived += _actions.HandleTouch;
            _host.RegionTouched += OnRegionTouched;
            _host.SessionDisconnected += _actions.ReleaseSession;
            _host.SessionConnected += _ => Dispatcher.UIThread.Post(UpdateDevices);
            _host.SessionDisconnected += OnSessionDisconnected;
            _host.Start();
            _previewInput = new PreviewInput(_actions);
            _previewInput.RegionTouched += (region, sample) =>
            {
                lock (_feedbackLock)
                {
                    _feedback.Handle(_previewInput.SessionId, sample.PointerId, region, sample.Action);
                    PostFeedback(sample.Action == TouchAction.Down ? region : null);
                }
            };

            ControlsUpdate current = _controls.CurrentControls();
            _layout.SelectedIndex = current.Layout switch { "two" => 0, "touchpad" => 2, _ => 1 };
            for (int i = 0; i < _regions.Count; i++)
                _regions[i].Load(current.Regions[i]);
            _touchpad.Load(current.Touchpad ?? new TouchpadSettings());
            _vibration.IsChecked = _controls.VibrateWhilePressed;
            _pressGuard.SelectedIndex = ClosestPressGuardIndex(_controls.PressGuardMs);
            _access.Text = $"Access code: {settings.SurfaceAccessCode}   |   IP: {NetworkUtil.GetLocalIPv4()}   |   TCP: {settings.SurfacePort}";
            _backends.Text = $"Keyboard: {keyboard.Description}\nMIDI: {midi.Description}";
            _warning.Text = _controls.CustomScreen
                ? "Custom JSON screen active. Remove ScreenPath from settings to edit the surface."
                : "";
            _preview.IsVisible = !_controls.CustomScreen;
            SetEnabled(true);
            _serverLight.SetActive(true);
            _serverIndicator.Text = "SERVER ON";
            _status.Text = "Server running. Connect the phone using Wi-Fi or USB.";
            UpdateDevices();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            _status.Text = $"Could not start the server: {ex.Message}";
        }
    }

    private void OnRegionTouched(SurfaceRegionEventArgs e)
    {
        lock (_feedbackLock)
        {
            if (e.Session.IsClosed)
                return;
            _feedback.Handle(e.Session.Id, e.Sample.PointerId, e.Region.Id, e.Sample.Action);
            PostFeedback(e.Sample.Action == TouchAction.Down ? e.Region.Id : null);
        }
    }

    private void OnPreviewPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border pad || _controls is null || _actions is null ||
            _previewInput is null || _saving || _closing || _controls.CustomScreen ||
            _previewPointers.ContainsKey(e.Pointer))
            return;
        if (!e.GetCurrentPoint(pad).Properties.IsLeftButtonPressed && e.Pointer.Type == PointerType.Mouse)
            return;
        string layout = _layout.SelectedIndex switch { 0 => "two", 2 => "touchpad", _ => "four" };
        if (layout != _controls.CurrentControls().Layout)
        {
            _status.Text = "Select Save and send to test the new layout.";
            return;
        }
        ScreenDefinition screen = _controls.CreateScreen(_actions.Profile);
        int index = _previewPads.IndexOf(pad);
        if (index < 0 || index >= screen.Regions.Count || _previewPointers.Count >= 256)
            return;
        byte id = Enumerable.Range(0, 256).Select(value => (byte)value)
            .First(value => _previewPointers.Values.All(pointer => pointer.Id != value));
        var pointer = new PreviewPointer(id, pad, screen, screen.Regions[index].Rect);
        _previewPointers.Add(e.Pointer, pointer);
        e.Pointer.Capture(pad);
        SendPreview(pointer, e.GetPosition(pad), TouchAction.Down);
        e.Handled = true;
    }

    private void OnPreviewMoved(object? sender, PointerEventArgs e)
    {
        if (_previewPointers.TryGetValue(e.Pointer, out PreviewPointer? pointer))
        {
            SendPreview(pointer, e.GetPosition(pointer.Pad), TouchAction.Move);
            e.Handled = true;
        }
    }

    private void OnPreviewReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && e.InitialPressMouseButton != MouseButton.Left)
            return;
        if (_previewPointers.Remove(e.Pointer, out PreviewPointer? pointer))
        {
            SendPreview(pointer, e.GetPosition(pointer.Pad), TouchAction.Up);
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void SendPreview(PreviewPointer pointer, Point position, TouchAction action)
    {
        if (pointer.Pad.Bounds.Width <= 0 || pointer.Pad.Bounds.Height <= 0)
            return;
        double x = pointer.Rect.X + position.X / pointer.Pad.Bounds.Width * pointer.Rect.Width;
        double y = pointer.Rect.Y + position.Y / pointer.Pad.Bounds.Height * pointer.Rect.Height;
        var sample = new TouchSample(action, pointer.Id, TouchFlags.None,
            (ushort)Math.Round(Math.Clamp(x, 0, 1) * 65535),
            (ushort)Math.Round(Math.Clamp(y, 0, 1) * 65535), 0,
            unchecked((uint)Environment.TickCount64));
        try
        {
            _previewInput?.Handle(pointer.Screen, sample);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            _status.Text = $"Preview input failed: {ex.Message}";
            CancelPreview();
        }
    }

    private void CancelPreview()
    {
        IPointer[] pointers = _previewPointers.Keys.ToArray();
        _previewPointers.Clear();
        foreach (IPointer pointer in pointers)
            pointer.Capture(null);
        _previewInput?.Cancel();
        if (_previewInput is not null)
        {
            lock (_feedbackLock)
            {
                _feedback.Disconnect(_previewInput.SessionId);
                PostFeedback(clearFlashes: true);
            }
        }
    }

    private void OnSessionDisconnected(SurfaceSession session)
    {
        lock (_feedbackLock)
        {
            _feedback.Disconnect(session.Id);
            PostFeedback(clearFlashes: true);
        }
        Dispatcher.UIThread.Post(UpdateDevices);
    }

    private void PostFeedback(string? flash = null, bool clearFlashes = false)
    {
        HashSet<string> pressed = _feedback.Snapshot();
        Dispatcher.UIThread.Post(() =>
        {
            _pressedRegions = pressed;
            if (clearFlashes)
                _flashUntil.Clear();
            if (flash is not null)
            {
                _flashUntil[flash] = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 120 / 1000;
                _feedbackTimer.Start();
            }
            RefreshFeedback();
        });
    }

    private void RefreshFeedback()
    {
        long now = Stopwatch.GetTimestamp();
        foreach (string region in _flashUntil.Where(item => item.Value <= now).Select(item => item.Key).ToArray())
            _flashUntil.Remove(region);
        for (int i = 0; i < _regions.Count; i++)
        {
            string id = _layout.SelectedIndex == 2 && i == 0 ? "touchpad" : _regions[i].Id;
            bool active = _pressedRegions.Contains(id) || _flashUntil.ContainsKey(id);
            _previewPads[i].Background = active ? PressedPadBrush : PadBrush;
            _regions[i].SetTouched(active);
        }
        if (_flashUntil.Count == 0)
            _feedbackTimer.Stop();
    }

    private void Log(string message)
    {
        Console.WriteLine(message);
        Dispatcher.UIThread.Post(() => _diagnostic.Text = message);
    }

    private void UpdateDevices()
    {
        if (_host is null)
            return;
        string[] sessions = _host.Sessions.Select(s => $"{s.DeviceName} ({s.Transport})").ToArray();
        _devices.Text = sessions.Length == 0 ? "Waiting for phones" : string.Join("\n", sessions);
        _phoneCount.Value = sessions.Length;
        _phoneLight.SetActive(sessions.Length > 0);
        _phoneIndicator.Text = sessions.Length == 0 ? "PHONE OFFLINE" : "PHONE CONNECTED";
    }

    private void SetEnabled(bool enabled)
    {
        _layout.IsEnabled = enabled && _controls?.CustomScreen == false;
        _editors.IsEnabled = enabled && _controls?.CustomScreen == false;
        _touchpad.View.IsEnabled = enabled && _controls?.CustomScreen == false;
        _vibration.IsEnabled = enabled;
        _pressGuard.IsEnabled = enabled;
        _save.IsEnabled = enabled;
    }

    private void UpdateRegionVisibility()
    {
        CancelPreview();
        bool touchpad = _layout.SelectedIndex == 2;
        _editors.IsVisible = !touchpad;
        _touchpad.View.IsVisible = touchpad;
        for (int i = 0; i < _regions.Count; i++)
        {
            _regions[i].View.IsVisible = !touchpad && (i < 2 || _layout.SelectedIndex == 1);
            _previewPads[i].IsVisible = touchpad ? i == 0 : _regions[i].View.IsVisible;
            if (_previewPads[i].Child is TextBlock label)
                label.Text = touchpad ? "" : _regions[i].PreviewLabel;
        }
        _preview.Columns = touchpad ? 1 : 2;
    }

    private async Task SaveAsync()
    {
        if (_controls is null)
            return;
        _saving = true;
        CancelPreview();
        _save.IsEnabled = false;
        try
        {
            if (!_controls.CustomScreen)
            {
                var regions = new List<RegionControl>();
                if (_layout.SelectedIndex == 2)
                    regions.AddRange(_controls.CurrentControls().Regions);
                else foreach (RegionEditor editor in _regions)
                    {
                        if (!editor.TryRead(out RegionControl? region, out string? error))
                        {
                            _status.Text = $"Button {editor.Number}: {error}";
                            return;
                        }
                        if (OperatingSystem.IsWindows() && region!.Type == "keyboard" &&
                            (editor.View.IsVisible || !string.IsNullOrWhiteSpace(region.Shortcut)) &&
                            !KeyboardEmulator.SupportsShortcut(region.Shortcut))
                        {
                            _status.Text = $"Button {editor.Number}: this shortcut is not supported on Windows.";
                            return;
                        }
                        regions.Add(region!);
                    }
                TouchpadSettings? touchpad = null;
                if (_layout.SelectedIndex == 2 && !_touchpad.TryRead(out touchpad, out string? touchpadError))
                {
                    _status.Text = touchpadError;
                    return;
                }
                string? errorMessage = await _controls.UpdateAsync(new ControlsUpdate(
                    _layout.SelectedIndex switch { 0 => "two", 2 => "touchpad", _ => "four" }, regions, touchpad));
                if (errorMessage is not null)
                {
                    _status.Text = errorMessage;
                    return;
                }
            }
            await _controls.SetVibrationAsync(_vibration.IsChecked == true);
            int guardIndex = Math.Clamp(_pressGuard.SelectedIndex, 0, PressGuardPresets.Length - 1);
            await _controls.SetPressGuardAsync(PressGuardPresets[guardIndex]);
            _status.Text = "Saved and sent to connected phones.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or InvalidOperationException)
        {
            _status.Text = $"Could not save configuration: {ex.Message}";
        }
        finally
        {
            _saving = false;
            _save.IsEnabled = true;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing)
            return;
        e.Cancel = true;
        if (_saving)
        {
            _status.Text = "Please wait for the save to finish before closing.";
            return;
        }
        _closing = true;
        CancelPreview();
        SetEnabled(false);
        try
        {
            if (_host is not null)
                await _host.DisposeAsync();
            _actions?.Dispose();
            Close();
        }
        catch (Exception ex)
        {
            _closing = false;
            _status.Text = $"Could not shut down cleanly: {ex.Message}";
        }
    }

    private static int ClosestPressGuardIndex(int value)
    {
        int best = 2; // 10 ms default
        int bestDiff = int.MaxValue;
        for (int i = 0; i < PressGuardPresets.Length; i++)
        {
            int diff = Math.Abs(PressGuardPresets[i] - value);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }
        return best;
    }
}
