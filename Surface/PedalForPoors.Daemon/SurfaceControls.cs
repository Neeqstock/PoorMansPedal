using PedalForPoors.Host;
using PedalForPoors.Surface.Core.Screens;

namespace PedalForPoors.Daemon;

internal sealed record RegionControl(string Id, string Shortcut, string Mode);
internal sealed record ControlsUpdate(string Layout, List<RegionControl> Regions);

internal sealed class SurfaceControls
{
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

    public object State(string accessCode)
    {
        KeyboardProfile profile = Volatile.Read(ref _profile);
        return new
        {
            layout = profile.SurfaceLayout == "two" ? "two" : "four",
            customScreen = CustomScreen,
            accessCode,
            profilePath = _profilePath,
            keyboard = _actions.Backend.Description,
            regions = RegionIds.Select(id =>
            {
                profile.Regions.TryGetValue(id, out ActionBinding? binding);
                return new RegionControl(id, binding?.Shortcut ?? "", binding?.Mode ?? "tap");
            }).ToArray(),
            sessions = _host.Sessions.Select(session => new
            {
                name = session.DeviceName,
                transport = session.Transport,
            }).ToArray(),
        };
    }

    public ScreenDefinition CreateScreen(KeyboardProfile profile)
    {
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
            if (profile.Regions.TryGetValue(region.Id, out ActionBinding? binding) && binding is not null)
            {
                region.Label = string.IsNullOrWhiteSpace(binding.Shortcut) ? "—" : binding.Shortcut;
                region.Action = new ActionDefinition { Type = "keyboard", Shortcut = binding.Shortcut, Mode = binding.Mode };
            }
            else
                region.Label = "—";
        }

        return screen;
    }

    public async Task<string?> UpdateAsync(ControlsUpdate? update)
    {
        if (CustomScreen)
            return "La schermata personalizzata è attiva: rimuovi --screen o ScreenPath per usare questo editor.";
        if (update is null || update.Layout is not ("two" or "four") || update.Regions is null ||
            update.Regions.Count != RegionIds.Length)
            return "Configurazione non valida.";

        var bindings = new Dictionary<string, ActionBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (RegionControl? region in update.Regions)
        {
            if (region is null || region.Shortcut is null || !RegionIds.Contains(region.Id, StringComparer.Ordinal) ||
                region.Mode is not ("tap" or "hold") ||
                !(ValidShortcut(region.Shortcut) ||
                  (update.Layout == "two" && region.Id is ("hat" or "clap") && string.IsNullOrWhiteSpace(region.Shortcut))) ||
                !bindings.TryAdd(region.Id, new ActionBinding { Shortcut = region.Shortcut.Trim(), Mode = region.Mode }))
                return "Controlla le scorciatoie: usa nomi validi come J o Ctrl+Shift+K e una modalità per ogni tasto.";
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
            };
            foreach (var binding in bindings)
                profile.Regions[binding.Key] = binding.Value;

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

    private static bool ValidShortcut(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut) || shortcut.Length > 100)
            return false;
        string[] parts = shortcut.Split('+');
        return parts.All(part => !string.IsNullOrWhiteSpace(part) && KeyMap.TryGetCode(part, out _)) &&
               parts.Any(part => !KeyMap.IsModifier(part));
    }
}
