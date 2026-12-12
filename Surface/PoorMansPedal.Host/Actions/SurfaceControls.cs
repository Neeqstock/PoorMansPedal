using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Host;

public sealed record RegionControl(
    string Id, string Shortcut, string Mode, string Type = "keyboard",
    int Channel = 1, int Note = 60, int Velocity = 100, int Controller = 0,
    int? PressValue = null, int? ReleaseValue = null, string When = "");
public sealed record ControlsUpdate(string Layout, List<RegionControl> Regions, TouchpadSettings? Touchpad = null);

public sealed class SurfaceControls
{
    public static NormalizedRect TouchpadRect => new(0.03, 0.03, 0.94, 0.94);
    private static readonly string[] RegionIds = ["kick", "snare", "hat", "clap"];
    private readonly SurfaceHost _host;
    private readonly ActionResolver _actions;
    private readonly string _profilePath;
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private KeyboardProfile _profile;

    public SurfaceControls(SurfaceHost host, ActionResolver actions, KeyboardProfile profile, string profilePath, bool customScreen)
    {
        _host = host;
        _actions = actions;
        _profile = profile;
        _profilePath = profilePath;
        CustomScreen = customScreen;
    }

    public bool CustomScreen { get; }

    public ControlsUpdate CurrentControls() => ControlsFor(Volatile.Read(ref _profile));

    private static ControlsUpdate ControlsFor(KeyboardProfile profile)
    {
        return new ControlsUpdate(profile.SurfaceLayout is "two" or "touchpad" ? profile.SurfaceLayout : "four",
            RegionIds.Select(id =>
            {
                profile.Regions.TryGetValue(id, out ActionBinding? binding);
                profile.SurfaceActions.TryGetValue(id, out ActionDefinition? action);
                string type = action?.Type ?? "keyboard";
                string when = type switch
                {
                    "midi" => action?.When is "press" or "release" or "both" ? action.When : "both",
                    "midiCc" => action?.PressValue is not null && action.ReleaseValue is not null ? "both"
                        : action?.ReleaseValue is not null ? "release" : "press",
                    _ => binding?.When is "press" or "release" or "both" ? binding.When : "press",
                };
                return new RegionControl(id, binding?.Shortcut ?? "", binding?.Mode ?? "tap",
                    type, action?.Channel ?? 1, action?.Note ?? 60,
                    action?.Velocity ?? 100, action?.Controller ?? 0, action?.PressValue, action?.ReleaseValue, when);
            }).ToList(), profile.Touchpad);
    }

    public bool VibrateWhilePressed => Volatile.Read(ref _profile).VibrateWhilePressed;
    public int PressGuardMs => Math.Clamp(Volatile.Read(ref _profile).PressGuardMs, 0, 1000);

    public object State(string accessCode)
    {
        KeyboardProfile profile = Volatile.Read(ref _profile);
        return new
        {
            layout = profile.SurfaceLayout == "two" ? "two" : "four",
            touchpadActive = profile.SurfaceLayout == "touchpad",
            customScreen = CustomScreen,
            vibrateWhilePressed = profile.VibrateWhilePressed,
            pressGuardMs = Math.Clamp(profile.PressGuardMs, 0, 1000),
            accessCode,
            profilePath = _profilePath,
            keyboard = _actions.Backend.Description,
            midi = _actions.Midi.Description,
            regions = ControlsFor(profile).Regions,
            sessions = _host.Sessions.Select(session => new
            {
                name = session.DeviceName,
                transport = session.Transport,
            }).ToArray(),
        };
    }

    public ScreenDefinition CreateScreen(KeyboardProfile profile)
    {
        if (profile.SurfaceLayout == "touchpad")
            return new ScreenDefinition
            {
                Id = "touchpad",
                Revision = profile.SurfaceRevision,
                Background = "#B88D53",
                BackgroundTexture = "wood",
                Regions = [new RegionDefinition
                {
                    Id = "touchpad",
                    Rect = TouchpadRect,
                    Shape = "rect",
                    Color = "#0A0A0A",
                    PressedColor = "#684728",
                    Action = new ActionDefinition { Type = "keyboard", Shortcut = "" },
                }],
            };
        ScreenDefinition screen = SurfaceHost.CreateDefaultScreen();
        screen.Revision = profile.SurfaceRevision;
        if (profile.SurfaceLayout == "two")
        {
            screen.Regions.RemoveRange(2, 2);
            screen.Regions[0].Rect = new NormalizedRect(0.03, 0.03, 0.455, 0.94);
            screen.Regions[1].Rect = new NormalizedRect(0.515, 0.03, 0.455, 0.94);
        }

        foreach (RegionDefinition region in screen.Regions)
        {
            if (profile.SurfaceActions.TryGetValue(region.Id, out ActionDefinition? action) && action is not null)
            {
                region.Action = action;
                region.Label = action.Type == "midi"
                    ? $"N{action.Note} V{action.Velocity} CH{action.Channel}"
                    : $"CC{action.Controller} {(action.PressValue is int press ? $"ON{press} " : "")}{(action.ReleaseValue is int release ? $"OFF{release} " : "")}CH{action.Channel}";
            }
            else if (profile.Regions.TryGetValue(region.Id, out ActionBinding? binding) && binding is not null)
            {
                region.Label = string.IsNullOrWhiteSpace(binding.Shortcut) ? "—" : binding.Shortcut;
                region.Action = new ActionDefinition
                {
                    Type = "keyboard",
                    Shortcut = binding.Shortcut,
                    Mode = binding.Mode,
                    When = binding.When,
                };
            }
            else
                region.Label = "—";
        }

        return screen;
    }

    public async Task<string?> UpdateAsync(ControlsUpdate? update)
    {
        if (CustomScreen)
            return "A custom screen is active: remove --screen or ScreenPath to use this editor.";
        if (update is null || update.Layout is not ("two" or "four" or "touchpad") || update.Regions is null ||
            update.Regions.Count != RegionIds.Length)
            return "Invalid configuration.";
        if (update.Layout == "touchpad" && (update.Touchpad is null ||
            update.Touchpad.DragIntervalMs is < 0 or > 1000 ||
            update.Touchpad.Onset is null || update.Touchpad.Drag is null || update.Touchpad.Release is null ||
            !update.Touchpad.Onset.IsValid() || !update.Touchpad.Drag.IsValid() || !update.Touchpad.Release.IsValid()))
            return "Check the touchpad MIDI channels and values.";

        var bindings = new Dictionary<string, ActionBinding>(StringComparer.OrdinalIgnoreCase);
        var actions = new Dictionary<string, ActionDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (RegionControl? region in update.Regions)
        {
            string defaultWhen = region?.Type == "midi" ? "both" : "press";
            string when = string.IsNullOrWhiteSpace(region?.When) ? defaultWhen : region!.When;
            if (region is null || region.Shortcut is null || !RegionIds.Contains(region.Id, StringComparer.Ordinal) ||
                region.Mode is not ("tap" or "hold") ||
                when is not ("press" or "release" or "both") ||
                region.Type is not ("keyboard" or "midi" or "midiCc") ||
                (region.Type == "keyboard" && !(ValidShortcut(region.Shortcut) ||
                  (update.Layout == "touchpad" && string.IsNullOrWhiteSpace(region.Shortcut)) ||
                  (update.Layout == "two" && region.Id is ("hat" or "clap") && string.IsNullOrWhiteSpace(region.Shortcut)))) ||
                (region.Type != "keyboard" && (region.Channel is < 1 or > 16)) ||
                (region.Type == "midi" && (region.Note is < 0 or > 127 || region.Velocity is < 1 or > 127)) ||
                (region.Type == "midiCc" && (region.Controller is < 0 or > 127 ||
                    region.PressValue is < 0 or > 127 || region.ReleaseValue is < 0 or > 127 ||
                    (!region.PressValue.HasValue && !region.ReleaseValue.HasValue))) ||
                !bindings.TryAdd(region.Id, new ActionBinding { Shortcut = region.Shortcut.Trim(), Mode = region.Mode, When = when }))
                return "Check the actions: shortcuts, channels and MIDI values must be valid.";

            if (region.Type != "keyboard")
                actions.Add(region.Id, new ActionDefinition
                {
                    Type = region.Type, Channel = region.Channel, Note = region.Note, Velocity = region.Velocity,
                    Controller = region.Controller, PressValue = region.PressValue, ReleaseValue = region.ReleaseValue,
                    When = region.Type == "midi" ? when : null,
                });
        }

        await _updateLock.WaitAsync();
        try
        {
            KeyboardProfile previous = _profile;
            var profile = new KeyboardProfile
            {
                Name = previous.Name,
                Regions = new Dictionary<string, ActionBinding>(previous.Regions, StringComparer.OrdinalIgnoreCase),
                SurfaceLayout = update.Layout,
                SurfaceRevision = checked(Math.Max(1, previous.SurfaceRevision) + 1),
                VibrateWhilePressed = previous.VibrateWhilePressed,
                PressGuardMs = previous.PressGuardMs,
                SurfaceActions = new Dictionary<string, ActionDefinition>(previous.SurfaceActions, StringComparer.OrdinalIgnoreCase),
                Touchpad = update.Touchpad ?? previous.Touchpad,
            };
            foreach (var binding in bindings)
                profile.Regions[binding.Key] = binding.Value;
            foreach (string id in RegionIds)
                profile.SurfaceActions.Remove(id);
            foreach (var action in actions)
                profile.SurfaceActions[action.Key] = action.Value;

            KeyboardProfileLoader.Save(profile, _profilePath);
            _actions.SetProfile(profile);
            Volatile.Write(ref _profile, profile);
            await _host.UpdateDefaultScreenAsync(CreateScreen(profile));
            return null;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public async Task SetVibrationAsync(bool enabled)
    {
        await _updateLock.WaitAsync();
        try
        {
            KeyboardProfile previous = _profile;
            var profile = new KeyboardProfile
            {
                Name = previous.Name,
                Regions = new Dictionary<string, ActionBinding>(previous.Regions, StringComparer.OrdinalIgnoreCase),
                SurfaceLayout = previous.SurfaceLayout,
                SurfaceRevision = previous.SurfaceRevision,
                SurfaceActions = new Dictionary<string, ActionDefinition>(previous.SurfaceActions, StringComparer.OrdinalIgnoreCase),
                VibrateWhilePressed = enabled,
                PressGuardMs = previous.PressGuardMs,
                Touchpad = previous.Touchpad,
            };
            KeyboardProfileLoader.Save(profile, _profilePath);
            Volatile.Write(ref _profile, profile);
            await _host.SetVibrationAsync(enabled);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public async Task SetPressGuardAsync(int pressGuardMs)
    {
        int clamped = Math.Clamp(pressGuardMs, 0, 1000);
        await _updateLock.WaitAsync();
        try
        {
            KeyboardProfile previous = _profile;
            var profile = new KeyboardProfile
            {
                Name = previous.Name,
                Regions = new Dictionary<string, ActionBinding>(previous.Regions, StringComparer.OrdinalIgnoreCase),
                SurfaceLayout = previous.SurfaceLayout,
                SurfaceRevision = previous.SurfaceRevision,
                SurfaceActions = new Dictionary<string, ActionDefinition>(previous.SurfaceActions, StringComparer.OrdinalIgnoreCase),
                VibrateWhilePressed = previous.VibrateWhilePressed,
                PressGuardMs = clamped,
                Touchpad = previous.Touchpad,
            };
            KeyboardProfileLoader.Save(profile, _profilePath);
            _actions.SetProfile(profile);
            Volatile.Write(ref _profile, profile);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private static bool ValidShortcut(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut) || shortcut.Length > 100)
            return false;
        string[] parts = shortcut.Split('+');
        return parts.All(part => !string.IsNullOrWhiteSpace(part) && KeyMap.TryGetCode(part, out _)) &&
               parts.Any(part => !KeyMap.IsModifier(part));
    }
}
