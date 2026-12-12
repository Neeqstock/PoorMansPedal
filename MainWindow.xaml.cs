using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using ConsoleEmulation;
using NITHlibrary.Nith.Module;
using NITHlibrary.Tools.Ports;
using NITHlibrary.Tools.Ports.Discovery;
using PoorMansPedal.Host;
using PoorMansPedal.Services;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Server;

namespace PoorMansPedal
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private AppSettings _settings = null!;
        private NithModule? _nithModule;
        private UDPreceiver? _udpReceiver;
        private Behaviors.ButtonPressBehavior? _buttonBehavior;
        private NithDeviceDiscoveryService? _discoveryService;
        private SurfaceHost? _surfaceHost;
        private ActionResolver? _surfaceActions;
        private bool _isRunning = false;

        public MainWindow()
        {
            InitializeComponent();
            LoadSettings();
            UpdateLocalIpDisplay();
            SetupConsoleRedirection();
            InitializeDiscoveryService();
            StartListening();
            StartSurfaceServer();
        }

        private void LoadSettings()
        {
            _settings = SettingsManager.Load();
            PortTextBox.Text = _settings.Port.ToString();
            Button1ShortcutTextBox.Text = _settings.Button1Shortcut;
            Button2ShortcutTextBox.Text = _settings.Button2Shortcut;

            if (string.IsNullOrWhiteSpace(_settings.SurfaceAccessCode))
            {
                _settings.SurfaceAccessCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                SettingsManager.Save(_settings);
            }

            SurfaceAccessCodeTextBlock.Text = _settings.SurfaceAccessCode;
        }

        private void UpdateLocalIpDisplay()
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                var ipAddresses = host.AddressList
                    .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
                    .Select(ip => ip.ToString());
                
                LocalIpTextBlock.Text = string.Join(", ", ipAddresses);
            }
            catch (Exception ex)
            {
                LocalIpTextBlock.Text = $"Error: {ex.Message}";
            }
        }

        private void SetupConsoleRedirection()
        {
            // Use ConsoleTextToTextBlock from NITHemulation
            var consoleWriter = new ConsoleTextToTextBlock(LogTextBlock, scrConsole);
            Console.SetOut(consoleWriter);
            
            LogMessage("Application started - Console redirected");
        }

        private void InitializeDiscoveryService()
        {
            try
            {
                _discoveryService = new NithDeviceDiscoveryService();
                
                var discoveryBehavior = new Behaviors.PhoneDiscoveryBehavior();
                _discoveryService.AddBehavior(discoveryBehavior);
                
                // Start the service immediately - it will run in the background
                _discoveryService.Start();
                
                LogMessage("Device Discovery Service started - listening on port 20500");
                LogMessage("Ready for phone discovery broadcasts");
            }
            catch (Exception ex)
            {
                LogMessage($"Error initializing discovery service: {ex.Message}");
            }
        }

        private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.Button1Shortcut = Button1ShortcutTextBox.Text;
            _settings.Button2Shortcut = Button2ShortcutTextBox.Text;
            
            SettingsManager.Save(_settings);
            
            // Update behavior if running
            if (_buttonBehavior != null)
            {
                _buttonBehavior.UpdateShortcuts(_settings.Button1Shortcut, _settings.Button2Shortcut);
            }
            
            LogMessage("Settings saved successfully!");
        }

        private void ApplyPortButton_Click(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(PortTextBox.Text, out int port) && port > 0 && port <= 65535)
            {
                _settings.Port = port;
                SettingsManager.Save(_settings);
                LogMessage($"Port set to {port}. Restart listening to apply changes.");
            }
            else
            {
                MessageBox.Show("Please enter a valid port number (1-65535).", "Invalid Port", 
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void StartStopButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning)
            {
                StopListening();
            }
            else
            {
                StartListening();
            }
        }

        private void StartListening()
        {
            try
            {
                // Create UDP receiver
                _udpReceiver = new UDPreceiver(_settings.Port);

                // Create button behavior
                _buttonBehavior = new Behaviors.ButtonPressBehavior
                {
                    Button1Shortcut = _settings.Button1Shortcut,
                    Button2Shortcut = _settings.Button2Shortcut
                };

                // Create NITH module
                _nithModule = new NithModule();
                _nithModule.SensorBehaviors.Add(_buttonBehavior);
                
                // Connect receiver to module
                _udpReceiver.Listeners.Add(_nithModule);
                _udpReceiver.Connect();

                _isRunning = true;
                StartStopButton.Content = "Stop Listening";
                StatusIndicator.Fill = new SolidColorBrush(Colors.Green);
                StatusTextBlock.Text = "Listening";
                
                LogMessage($"Started listening on port {_settings.Port}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error starting listener: {ex.Message}", "Error", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
                LogMessage($"Error: {ex.Message}");
            }
        }

        private void StopListening()
        {
            try
            {
                _udpReceiver?.Dispose();
                _udpReceiver = null;
                _nithModule?.Dispose();
                _nithModule = null;
                _buttonBehavior = null;

                _isRunning = false;
                StartStopButton.Content = "Start Listening";
                StatusIndicator.Fill = new SolidColorBrush(Colors.Red);
                StatusTextBlock.Text = "Stopped";
                
                LogMessage("Stopped listening");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error stopping listener: {ex.Message}", "Error", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
                LogMessage($"Error: {ex.Message}");
            }
        }

        private void StartSurfaceServer()
        {
            try
            {
                _surfaceHost = new SurfaceHost(
                    _settings.SurfacePort,
                    _settings.SurfaceAccessCode,
                    LogMessage);

                _surfaceHost.Screen = ScreenLoader.Load(_settings.ScreenPath, LogMessage);
                _surfaceHost.SessionConnected += _ => RefreshSurfaceSessions();
                _surfaceHost.SessionDisconnected += _ => RefreshSurfaceSessions();
                _surfaceHost.SessionResized += _ => RefreshSurfaceSessions();
                _surfaceHost.RegionTouched += OnSurfaceRegionTouched;

                _surfaceActions = new ActionResolver(
                    KeyboardProfileLoader.Resolve(null, _settings),
                    new KeyboardEmulator());
                _surfaceHost.RegionTouched += _surfaceActions.Handle;
                _surfaceHost.SessionDisconnected += _surfaceActions.ReleaseSession;

                _surfaceHost.Start();

                SurfaceStatusIndicator.Fill = new SolidColorBrush(Colors.Green);
                SurfaceStatusTextBlock.Text = $"Listening on {_settings.SurfacePort}";
                SurfaceAccessCodeTextBlock.Text = _settings.SurfaceAccessCode;

                LogMessage($"Surface server listening on TCP {_settings.SurfacePort} (UDP discovery 27301)");
                LogMessage($"Surface actions: profile '{_surfaceActions.Profile.Name}', backend: {_surfaceActions.Backend.Description}");
            }
            catch (Exception ex)
            {
                try
                {
                    _surfaceHost?.DisposeAsync().AsTask().Wait(1000);
                }
                catch
                {
                }

                _surfaceHost = null;
                SurfaceStatusIndicator.Fill = new SolidColorBrush(Colors.Red);
                SurfaceStatusTextBlock.Text = "Error";
                LogMessage($"Error starting surface server: {ex.Message}");
            }
        }

        private void EditProfile_Click(object sender, RoutedEventArgs e)
        {
            string path = string.IsNullOrWhiteSpace(_settings.KeyboardProfilePath)
                ? KeyboardProfileLoader.DefaultPath
                : _settings.KeyboardProfilePath;

            var editor = new ProfileEditorWindow(KeyboardProfileLoader.Resolve(null, _settings), path) { Owner = this };

            if (editor.ShowDialog() == true && editor.SavedProfile is { } profile)
            {
                _surfaceActions?.SetProfile(profile);
                LogMessage($"Keyboard profile '{profile.Name}' saved to {path}");
            }
        }

        private void RefreshSurfaceSessions()
        {
            Dispatcher.BeginInvoke(() =>
            {
                SurfaceSessionsListBox.Items.Clear();

                if (_surfaceHost is null)
                    return;

                foreach (SurfaceSession session in _surfaceHost.Sessions)
                {
                    SurfaceSessionsListBox.Items.Add(
                        $"{session.DeviceName} · {session.Transport} · {session.ScreenWidth}x{session.ScreenHeight}");
                }

                SurfaceStatusTextBlock.Text = _surfaceHost.Sessions.Count == 0
                    ? $"Listening on {_settings.SurfacePort}"
                    : $"{_surfaceHost.Sessions.Count} phone(s) connected";
            });
        }

        private void OnSurfaceRegionTouched(SurfaceRegionEventArgs e)
        {
            string action = e.Sample.Action switch
            {
                TouchAction.Down => "DOWN",
                TouchAction.Up => "UP",
                TouchAction.Cancel => "CANCEL",
                _ => "MOVE",
            };

            LogMessage(
                $"Surface {e.Session.DeviceName}: {e.Region.Id} {action} " +
                $"({e.DispatchMicroseconds:F1} µs)");

            Dispatcher.BeginInvoke(() =>
            {
                SurfaceLastTouchTextBlock.Text =
                    $"Last touch: {e.Region.Id} {action} from {e.Session.DeviceName} " +
                    $"· PC dispatch {e.DispatchMicroseconds:F1} µs";
            });
        }

        private void DiscoverButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DevicesListBox.Items.Clear();
                
                if (_discoveryService != null)
                {
                    // Refresh the UI with currently discovered devices
                    var devices = _discoveryService.DiscoveredDevices;
                    if (devices.Any())
                    {
                        foreach (var device in devices.Values)
                        {
                            DevicesListBox.Items.Add($"{device.DeviceType} - {device.DeviceIP}:{device.DevicePort}");
                        }
                        LogMessage($"Found {devices.Count} device(s)");
                    }
                    else
                    {
                        LogMessage("No devices discovered yet. Press 'Find Receivers' on your phone.");
                        DevicesListBox.Items.Add("Waiting for device broadcasts...");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error refreshing devices: {ex.Message}", "Error", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
                LogMessage($"Error: {ex.Message}");
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
            LogMessage("Minimized to taskbar");
        }

        private void LogMessage(string message)
        {
            // Never block the surface read loop (or any other caller) on UI work.
            Dispatcher.BeginInvoke(() =>
            {
                string timestamp = DateTime.Now.ToString("HH:mm:ss");
                LogTextBlock.Text += $"[{timestamp}] {message}\n";
            });
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            StopListening();
            _discoveryService?.Stop();
            _discoveryService?.Dispose();

            _surfaceActions?.Dispose();
            _surfaceActions = null;

            try
            {
                _surfaceHost?.DisposeAsync().AsTask().Wait(2000);
            }
            catch
            {
            }

            _surfaceHost = null;
            base.OnClosing(e);
        }
    }
}
