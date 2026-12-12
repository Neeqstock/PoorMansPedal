using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PoorMansPedal.Host;

namespace PoorMansPedal.Desktop;

internal sealed class TouchpadEditor
{
    private static readonly int[] DragIntervalPresets = [0, 5, 10, 15, 25, 50, 100];
    private readonly CheckBox _multitouch = new() { Content = "Enable multitouch" };
    private readonly CheckBox _midi = new() { Content = "Enable MIDI mapping" };
    private readonly CheckBox _invertX = new() { Content = "Invert X (right to left)" };
    private readonly CheckBox _invertY = new() { Content = "Invert Y (bottom to top)", IsChecked = true };
    private readonly ComboBox _dragInterval = new() { ItemsSource = new[] { "Off (0 ms)", "5 ms", "10 ms", "15 ms", "25 ms", "50 ms", "100 ms" } };
    private readonly MappingEditor _onset = new("Touch onset");
    private readonly MappingEditor _drag = new("Touch drag");
    private readonly MappingEditor _release = new("Touch release");

    public TouchpadEditor()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(_multitouch);
        panel.Children.Add(_midi);
        panel.Children.Add(_invertX);
        panel.Children.Add(_invertY);
        var rateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        rateRow.Children.Add(new TextBlock { Text = "Drag MIDI rate limit", VerticalAlignment = VerticalAlignment.Center });
        rateRow.Children.Add(_dragInterval);
        panel.Children.Add(rateRow);
        panel.Children.Add(new TextBlock
        {
            Text = "Each event can send CCs and a note message. Coordinates span the touchpad inside the border.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(_onset.View);
        panel.Children.Add(_drag.View);
        panel.Children.Add(_release.View);
        View = panel;
    }

    public Control View { get; }

    public void Load(TouchpadSettings settings)
    {
        _multitouch.IsChecked = settings.Multitouch;
        _midi.IsChecked = settings.MidiEnabled;
        _invertX.IsChecked = settings.InvertX;
        _invertY.IsChecked = settings.InvertY;
        _dragInterval.SelectedIndex = ClosestPresetIndex(settings.DragIntervalMs);
        _onset.Load(settings.Onset);
        _drag.Load(settings.Drag);
        _release.Load(settings.Release);
    }

    public bool TryRead(out TouchpadSettings? settings, out string? error)
    {
        settings = null;
        if (!_onset.TryRead(out var onset) || !_drag.TryRead(out var drag) || !_release.TryRead(out var release))
        {
            error = "Use channels 1–16, notes and CC values 0–127, and note-on velocity 1–127.";
            return false;
        }
        int intervalIndex = Math.Clamp(_dragInterval.SelectedIndex, 0, DragIntervalPresets.Length - 1);
        settings = new TouchpadSettings
        {
            Multitouch = _multitouch.IsChecked == true,
            MidiEnabled = _midi.IsChecked == true,
            InvertX = _invertX.IsChecked == true,
            InvertY = _invertY.IsChecked == true,
            DragIntervalMs = DragIntervalPresets[intervalIndex],
            Onset = onset, Drag = drag, Release = release,
        };
        error = null;
        return true;
    }

    private static int ClosestPresetIndex(int value)
    {
        int best = 3; // 15 ms default
        int bestDiff = int.MaxValue;
        for (int i = 0; i < DragIntervalPresets.Length; i++)
        {
            int diff = Math.Abs(DragIntervalPresets[i] - value);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }
        return best;
    }

    private sealed class MappingEditor
    {
        private readonly CheckBox _enabled;
        private readonly ComboBox _position = new() { ItemsSource = new[] { "Current position", "Origin position" } };
        private readonly TextBox _channel = new() { Width = 70 };
        private readonly TextBox _x = new() { Width = 70, Watermark = "Off" };
        private readonly TextBox _y = new() { Width = 70, Watermark = "Off" };
        private readonly TextBox _fixed = new() { Width = 70, Watermark = "Off" };
        private readonly TextBox _value = new() { Width = 70 };
        private readonly ComboBox _noteMessage = new() { ItemsSource = new[] { "No note", "Note on", "Note off" } };
        private readonly ComboBox _noteSource = new() { ItemsSource = new[] { "Fixed", "X", "Y" } };
        private readonly TextBox _note = new() { Width = 70 };
        private readonly ComboBox _velocitySource = new() { ItemsSource = new[] { "Fixed", "X", "Y" } };
        private readonly TextBox _velocity = new() { Width = 70 };
        private readonly WrapPanel _noteFields = new();
        private readonly WrapPanel _velocityFields = new();
        private int _savedNote = 60;
        private int _savedVelocity = 100;

        public MappingEditor(string title)
        {
            _enabled = new CheckBox { Content = title };
            var fields = new WrapPanel();
            fields.Children.Add(Field("Position", _position));
            fields.Children.Add(Field("Channel", _channel));
            fields.Children.Add(Field("X CC", _x));
            fields.Children.Add(Field("Y CC", _y));
            fields.Children.Add(Field("Fixed CC", _fixed));
            fields.Children.Add(Field("Fixed value", _value));
            _noteFields.Children.Add(Field("Note number source", _noteSource));
            _noteFields.Children.Add(Field("Fixed note (0–127)", _note));
            _velocityFields.Children.Add(Field("Velocity source", _velocitySource));
            _velocityFields.Children.Add(Field("Fixed velocity (1–127)", _velocity));
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(_enabled);
            panel.Children.Add(fields);
            panel.Children.Add(Field("Note message", _noteMessage));
            panel.Children.Add(_noteFields);
            panel.Children.Add(_velocityFields);
            View = new Border
            {
                BorderThickness = new Thickness(1), BorderBrush = Brush.Parse("#6e5639"),
                Background = Brush.Parse("#202321"), Padding = new Thickness(12), Child = panel,
            };
            _noteMessage.SelectionChanged += (_, _) => UpdateNoteFields();
            _noteSource.SelectionChanged += (_, _) => UpdateNoteFields();
            _velocitySource.SelectionChanged += (_, _) => UpdateNoteFields();
        }

        public Control View { get; }

        private static Control Field(string title, Control input)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 4), Spacing = 4 };
            panel.Children.Add(new TextBlock { Text = title });
            panel.Children.Add(input);
            return panel;
        }

        public void Load(TouchpadEventMapping mapping)
        {
            _enabled.IsChecked = mapping.Enabled;
            _position.SelectedIndex = mapping.Position == "origin" ? 1 : 0;
            _channel.Text = mapping.Channel.ToString();
            _x.Text = mapping.XController?.ToString() ?? "";
            _y.Text = mapping.YController?.ToString() ?? "";
            _fixed.Text = mapping.FixedController?.ToString() ?? "";
            _value.Text = mapping.FixedValue.ToString();
            _noteMessage.SelectedIndex = mapping.NoteMessage switch { "on" => 1, "off" => 2, _ => 0 };
            _noteSource.SelectedIndex = SourceIndex(mapping.NoteSource);
            _savedNote = mapping.Note;
            _note.Text = mapping.Note.ToString();
            _velocitySource.SelectedIndex = SourceIndex(mapping.VelocitySource);
            _savedVelocity = mapping.Velocity;
            _velocity.Text = mapping.Velocity.ToString();
            UpdateNoteFields();
        }

        private void UpdateNoteFields()
        {
            _noteFields.IsVisible = _noteMessage.SelectedIndex is 1 or 2;
            _velocityFields.IsVisible = _noteMessage.SelectedIndex == 1;
            _note.IsEnabled = _noteSource.SelectedIndex == 0;
            _velocity.IsEnabled = _velocitySource.SelectedIndex == 0;
        }

        private static int SourceIndex(string source) => source switch { "x" => 1, "y" => 2, _ => 0 };
        private static string Source(int index) => index switch { 1 => "x", 2 => "y", _ => "fixed" };

        public bool TryRead(out TouchpadEventMapping mapping)
        {
            mapping = new TouchpadEventMapping();
            if (!int.TryParse(_channel.Text, out int channel) ||
                !OptionalInt(_x.Text, out int? x) || !OptionalInt(_y.Text, out int? y) ||
                !OptionalInt(_fixed.Text, out int? fixedController) || !int.TryParse(_value.Text, out int value))
                return false;
            bool noteUsed = _noteMessage.SelectedIndex is 1 or 2 && _noteSource.SelectedIndex == 0;
            bool velocityUsed = _noteMessage.SelectedIndex == 1 && _velocitySource.SelectedIndex == 0;
            int note = _savedNote, velocity = _savedVelocity;
            if (noteUsed && !int.TryParse(_note.Text, out note) ||
                velocityUsed && !int.TryParse(_velocity.Text, out velocity))
                return false;
            mapping.Enabled = _enabled.IsChecked == true;
            mapping.Position = _position.SelectedIndex == 1 ? "origin" : "current";
            mapping.Channel = channel;
            mapping.XController = x;
            mapping.YController = y;
            mapping.FixedController = fixedController;
            mapping.FixedValue = value;
            mapping.NoteMessage = _noteMessage.SelectedIndex switch { 1 => "on", 2 => "off", _ => "none" };
            mapping.NoteSource = Source(_noteSource.SelectedIndex);
            mapping.Note = note;
            mapping.VelocitySource = Source(_velocitySource.SelectedIndex);
            mapping.Velocity = velocity;
            return mapping.IsValid();
        }

        private static bool OptionalInt(string? text, out int? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
                return true;
            if (!int.TryParse(text, out int parsed))
                return false;
            value = parsed;
            return true;
        }
    }
}
