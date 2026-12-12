using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PoorMansPedal.Host;

namespace PoorMansPedal.Desktop;

internal sealed class RegionEditor
{
    private readonly ComboBox _type = new() { ItemsSource = new[] { "Keyboard", "MIDI note", "MIDI control change" } };
    private readonly ComboBox _when = new() { ItemsSource = new[] { "Only press", "Only release", "Press & release" } };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Tap", "Hold" } };
    private readonly TextBox _shortcut = new() { Width = 150, Watermark = "e.g. Ctrl+J" };
    private readonly TextBox _channel = new() { Width = 70 };
    private readonly TextBox _note = new() { Width = 70 };
    private readonly TextBox _velocity = new() { Width = 70 };
    private readonly TextBox _controller = new() { Width = 70 };
    private readonly TextBox _press = new() { Width = 70, Text = "127" };
    private readonly TextBox _release = new() { Width = 70, Text = "0" };
    private readonly Control _pressField;
    private readonly Control _releaseField;
    private readonly WrapPanel _keyboardFields = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel _midiFields = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel _noteFields = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel _ccFields = new() { Orientation = Orientation.Horizontal };
    private readonly IndicatorLight _touchLight = new();

    public RegionEditor(string id, int number)
    {
        Id = id;
        Number = number;
        var content = new StackPanel { Spacing = 8 };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(_touchLight);
        title.Children.Add(new TextBlock { Text = $"BUTTON {number}", FontWeight = FontWeight.SemiBold,
            Foreground = Brush.Parse("#d9c7ab") });
        content.Children.Add(title);
        var topRow = new WrapPanel { Orientation = Orientation.Horizontal };
        topRow.Children.Add(Field("Action", _type));
        topRow.Children.Add(Field("Send on", _when));
        content.Children.Add(topRow);
        _keyboardFields.Children.Add(Field("Shortcut", _shortcut));
        _keyboardFields.Children.Add(Field("Mode", _mode));
        _midiFields.Children.Add(Field("Channel (1–16)", _channel));
        _noteFields.Children.Add(Field("Note (0–127)", _note));
        _noteFields.Children.Add(Field("Velocity (1–127)", _velocity));
        _pressField = Field("Press (0–127)", _press);
        _releaseField = Field("Release (0–127)", _release);
        _ccFields.Children.Add(Field("Controller (0–127)", _controller));
        _ccFields.Children.Add(_pressField);
        _ccFields.Children.Add(_releaseField);
        content.Children.Add(_keyboardFields);
        content.Children.Add(_midiFields);
        content.Children.Add(_noteFields);
        content.Children.Add(_ccFields);
        View = new Border
        {
            Margin = new Thickness(0, 0, 12, 12),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush.Parse("#6e5639"),
            Background = Brush.Parse("#202321"),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(12),
            Child = content,
        };
        _type.SelectionChanged += (_, _) =>
        {
            if (_type.SelectedIndex == 1 && _when.SelectedIndex < 0)
                _when.SelectedIndex = 2;
            UpdateFields();
            Changed?.Invoke();
        };
        _when.SelectionChanged += (_, _) => { UpdateFields(); Changed?.Invoke(); };
        _mode.SelectionChanged += (_, _) => { UpdateFields(); Changed?.Invoke(); };
        foreach (TextBox field in new[] { _shortcut, _channel, _note, _velocity, _controller, _press, _release })
            field.TextChanged += (_, _) => Changed?.Invoke();
    }

    public string Id { get; }
    public int Number { get; }
    public Border View { get; }
    public event Action? Changed;

    public void SetTouched(bool touched) => _touchLight.SetActive(touched);

    public string PreviewLabel => _type.SelectedIndex switch
    {
        1 => $"N{_note.Text} V{_velocity.Text} CH{_channel.Text}",
        2 => $"CC{_controller.Text} {CcLabel()}CH{_channel.Text}",
        _ => string.IsNullOrWhiteSpace(_shortcut.Text) ? "—" : _shortcut.Text,
    };

    private string CcLabel() =>
        (_when.SelectedIndex == 1 || string.IsNullOrWhiteSpace(_press.Text) ? "" : $"ON{_press.Text} ") +
        (_when.SelectedIndex == 0 || string.IsNullOrWhiteSpace(_release.Text) ? "" : $"OFF{_release.Text} ");

    private static Control Field(string title, Control control)
    {
        var field = new StackPanel { Margin = new Thickness(0, 0, 12, 4), Spacing = 4 };
        field.Children.Add(new TextBlock { Text = title });
        field.Children.Add(control);
        return field;
    }

    public void Load(RegionControl region)
    {
        _type.SelectedIndex = region.Type switch { "midi" => 1, "midiCc" => 2, _ => 0 };
        _mode.SelectedIndex = region.Mode == "hold" ? 1 : 0;
        _when.SelectedIndex = region.When switch { "release" => 1, "both" => 2, _ => 0 };
        _shortcut.Text = region.Shortcut;
        _channel.Text = region.Channel.ToString();
        _note.Text = region.Note.ToString();
        _velocity.Text = region.Velocity.ToString();
        _controller.Text = region.Controller.ToString();
        _press.Text = (region.PressValue ?? 127).ToString();
        _release.Text = (region.ReleaseValue ?? 0).ToString();
        UpdateFields();
    }

    private void UpdateFields()
    {
        bool isKeyboard = _type.SelectedIndex == 0;
        bool isHold = isKeyboard && _mode.SelectedIndex == 1;
        _keyboardFields.IsVisible = isKeyboard;
        _midiFields.IsVisible = _type.SelectedIndex is 1 or 2;
        _noteFields.IsVisible = _type.SelectedIndex == 1;
        _ccFields.IsVisible = _type.SelectedIndex == 2;
        _when.IsEnabled = !isHold;
        if (isHold && _when.SelectedIndex != 2)
            _when.SelectedIndex = 2;
        _pressField.IsVisible = _when.SelectedIndex != 1;
        _releaseField.IsVisible = _when.SelectedIndex != 0;
    }

    public bool TryRead(out RegionControl? result, out string? error)
    {
        result = null;
        error = null;
        int channel = 1, note = 60, velocity = 100, controller = 0;
        int? press = null, release = null;
        int whenIndex = _when.SelectedIndex;
        if (_type.SelectedIndex != 0 && !int.TryParse(_channel.Text, out channel) ||
            _type.SelectedIndex == 1 && (!int.TryParse(_note.Text, out note) || !int.TryParse(_velocity.Text, out velocity)) ||
            _type.SelectedIndex == 2 && (!int.TryParse(_controller.Text, out controller) ||
                (whenIndex != 1 && !RequiredInt(_press.Text, out press)) ||
                (whenIndex != 0 && !RequiredInt(_release.Text, out release))))
        {
            error = "MIDI values must be whole numbers.";
            return false;
        }

        string when = whenIndex switch { 1 => "release", 2 => "both", _ => "press" };
        result = new RegionControl(Id, _shortcut.Text ?? "", _mode.SelectedIndex == 1 ? "hold" : "tap",
            _type.SelectedIndex switch { 1 => "midi", 2 => "midiCc", _ => "keyboard" },
            channel, note, velocity, controller, press, release, when);
        return true;
    }

    private static bool RequiredInt(string? text, out int? result)
    {
        bool valid = int.TryParse(text, out int value);
        result = valid ? value : null;
        return valid;
    }
}
