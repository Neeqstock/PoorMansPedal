using System.Collections.ObjectModel;
using System.Windows;
using PoorMansPedal.Host;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal
{
    /// <summary>
    /// Edits the region-to-shortcut bindings of a keyboard profile and saves it to JSON.
    /// </summary>
    public partial class ProfileEditorWindow : Window
    {
        private readonly string _path;
        private readonly string _surfaceLayout;
        private readonly int _surfaceRevision;
        private readonly bool _vibrateWhilePressed;
        private readonly int _pressGuardMs;
        private readonly Dictionary<string, ActionDefinition> _surfaceActions;
        private readonly TouchpadSettings _touchpad;
        private readonly ObservableCollection<BindingRow> _rows = new();

        public KeyboardProfile? SavedProfile { get; private set; }

        public ProfileEditorWindow(KeyboardProfile profile, string path)
        {
            InitializeComponent();

            _path = path;
            _surfaceLayout = profile.SurfaceLayout;
            _surfaceRevision = profile.SurfaceRevision;
            _vibrateWhilePressed = profile.VibrateWhilePressed;
            _pressGuardMs = profile.PressGuardMs;
            _surfaceActions = new(profile.SurfaceActions, StringComparer.OrdinalIgnoreCase);
            _touchpad = profile.Touchpad;
            NameTextBox.Text = profile.Name;
            PathTextBlock.Text = $"Saved to {path}";
            ModeColumn.ItemsSource = new[] { "tap", "hold" };

            foreach (var (regionId, binding) in profile.Regions)
                _rows.Add(new BindingRow { RegionId = regionId, Shortcut = binding.Shortcut, Mode = binding.IsHold ? "hold" : "tap" });

            BindingsGrid.ItemsSource = _rows;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            BindingsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);

            var profile = new KeyboardProfile
            {
                Name = string.IsNullOrWhiteSpace(NameTextBox.Text) ? "custom" : NameTextBox.Text.Trim(),
                SurfaceLayout = _surfaceLayout,
                SurfaceRevision = _surfaceRevision,
                VibrateWhilePressed = _vibrateWhilePressed,
                PressGuardMs = _pressGuardMs,
                SurfaceActions = new(_surfaceActions, StringComparer.OrdinalIgnoreCase),
                Touchpad = _touchpad,
            };

            foreach (BindingRow row in _rows)
            {
                if (string.IsNullOrWhiteSpace(row.RegionId) || string.IsNullOrWhiteSpace(row.Shortcut))
                    continue;

                profile.Regions[row.RegionId.Trim()] = new ActionBinding { Shortcut = row.Shortcut.Trim(), Mode = row.Mode };
            }

            try
            {
                KeyboardProfileLoader.Save(profile, _path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not save profile: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            SavedProfile = profile;
            DialogResult = true;
        }

        private sealed class BindingRow
        {
            public string RegionId { get; set; } = string.Empty;
            public string Shortcut { get; set; } = string.Empty;
            public string Mode { get; set; } = "tap";
        }
    }
}
