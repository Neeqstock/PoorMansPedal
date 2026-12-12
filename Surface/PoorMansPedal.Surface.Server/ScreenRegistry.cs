using System.Collections.Concurrent;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Surface.Server;

public sealed class ScreenRegistry
{
    private readonly ConcurrentDictionary<string, ScreenDefinition> _screens = new();
    private string _defaultScreenId = string.Empty;

    public ScreenDefinition? Get(string id) =>
        _screens.TryGetValue(id, out ScreenDefinition? screen) ? screen : null;

    public void Set(ScreenDefinition screen)
    {
        _screens[screen.Id] = screen;
        if (string.IsNullOrEmpty(_defaultScreenId))
            _defaultScreenId = screen.Id;
    }

    public void SetDefault(ScreenDefinition screen)
    {
        _screens[screen.Id] = screen;
        _defaultScreenId = screen.Id;
    }

    public ScreenDefinition? GetDefault()
    {
        if (string.IsNullOrEmpty(_defaultScreenId))
            return null;

        return Get(_defaultScreenId);
    }
}
