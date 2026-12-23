using System.Text.Json;
using System.Text.Json.Serialization;
using BetterAula.Core;

namespace BetterAula.Services;

/// <param name="App">The application this profile belongs to, or null for the default profile.</param>
/// <param name="Parent">The profile it inherits from. Whatever differs from the parent's settings is its own.</param>
/// <param name="Settings">All of its settings, inherited ones included.</param>
/// <param name="Gamepad">Its virtual controller. Inherited like the rest, but kept only on this PC.</param>
internal sealed record AppProfile(string Id, string Name, string? App, string? Parent, BoardState Settings, GamepadMap Gamepad)
{
    [JsonIgnore] public bool IsDefault => App is null;
}

/// <summary>
/// BetterAula's own profiles, as many as wanted, kept on this PC. The active one is written to one of the keyboard's three slots,
/// <see cref="HomeSlot"/>; the other two are the keyboard's on-board memory and are left alone. For the UI thread.
/// </summary>
internal sealed class ProfileStore
{
    private sealed record Saved(int HomeSlot, string ActiveId, List<AppProfile> Profiles);

    private readonly string dataFolder;
    private string? path;
    private List<AppProfile> profiles = [];
    private string activeId = "";

    public Action<string>? Notice { get; set; }
    public IReadOnlyList<AppProfile> Profiles => profiles;
    /// <summary>False until a keyboard was connected once: the default profile starts from what it holds.</summary>
    public bool Ready => profiles.Count > 0;
    public int HomeSlot { get; private set; }
    public AppProfile? Active => Find(activeId);
    public AppProfile? Default => profiles.Find(p => p.IsDefault);

    public ProfileStore(string dataFolder)
    {
        this.dataFolder = dataFolder;
        path = Path.Combine(dataFolder, "profiles.json");
        try
        {
            if (!File.Exists(path)) return;
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is not { Profiles.Count: > 0, HomeSlot: >= 0 and < 3 } saved) throw new JsonException("Empty");
            foreach (AppProfile profile in saved.Profiles)
                if (string.IsNullOrEmpty(profile.Id) || string.IsNullOrEmpty(profile.Name)) throw new JsonException("Unnamed profile");
                else profile.Settings.Validate(profile.Settings);
            if (saved.Profiles.Count(p => p.IsDefault) != 1 || saved.Profiles.DistinctBy(p => p.Id).Count() != saved.Profiles.Count) throw new JsonException("Mixed up profiles");
            (HomeSlot, activeId, profiles) = (saved.HomeSlot, saved.ActiveId, saved.Profiles);
            // Profiles saved before they had gamepad settings of their own.
            if (profiles.Any(p => p.Gamepad is not { IsValid: true }))
            {
                GamepadMap shared = SharedGamepad();
                profiles = [.. profiles.Select(p => p.Gamepad is { IsValid: true } ? p : p with { Gamepad = shared })];
            }
            if (profiles.Any(p => p.Parent is string parent && (Find(parent) is null || !CanLink(p.Id, parent)))) throw new JsonException("Impossible links");
            if (Active is null) activeId = Default!.Id;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or NullReferenceException)
        {
            // Set it aside so it can be rescued by hand, and start again from what the keyboard holds.
            (profiles, activeId) = ([], "");
            try { File.Move(path, $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}"); } catch (Exception move) when (move is IOException or UnauthorizedAccessException) { path = null; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { path = null; } // Never save over profiles that couldn't be read.
    }

    /// <summary>Earlier versions had one gamepad.json for all profiles.</summary>
    private GamepadMap SharedGamepad()
    {
        try { return GamepadMap.FromJson(File.ReadAllText(Path.Combine(dataFolder, "gamepad.json"))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { return new GamepadMap(); }
    }

    /// <summary>The first run: what the keyboard uses now becomes the default profile, in the slot it is already in.</summary>
    public void Start(int slot, BoardState board)
    {
        HomeSlot = slot;
        profiles = [new AppProfile(NewId(), "Default", null, null, board, SharedGamepad())];
        activeId = profiles[0].Id;
        Save();
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
    public AppProfile? Find(string? id) => profiles.Find(p => p.Id == id);

    /// <summary>The profile for a program, by its name without .exe.</summary>
    public AppProfile? Match(string program) =>
        profiles.Find(p => p.App is string app && string.Equals(Path.GetFileNameWithoutExtension(app), program, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>Adds a profile for an application, with the active one's gamepad settings, or returns the one it already has.</summary>
    public AppProfile Add(string name, string app, BoardState settings)
    {
        if (profiles.Find(p => string.Equals(p.App, app, StringComparison.OrdinalIgnoreCase)) is AppProfile existing) return existing;
        AppProfile added = new(NewId(), name, app, null, settings, Active?.Gamepad ?? new GamepadMap());
        profiles.Add(added);
        Save();
        return added;
    }

    /// <summary>Profiles that inherited from it keep the settings they have.</summary>
    public void Remove(string id)
    {
        if (Find(id) is not { IsDefault: false } removed) return;
        profiles.Remove(removed);
        foreach (AppProfile child in profiles.Where(p => p.Parent == id).ToList()) Replace(child with { Parent = null });
        if (activeId == id) activeId = Default!.Id;
        Save();
    }

    public void Rename(string id, string name)
    {
        if (name.Length == 0 || Find(id) is not AppProfile profile || profile.Name == name) return;
        Replace(profile with { Name = name });
        Save();
    }

    public void Activate(string id)
    {
        if (id == activeId || Find(id) is null) return;
        activeId = id;
        Save();
    }

    /// <summary>Changes a profile's settings. Profiles linked to it follow, except where they have their own.</summary>
    public void Update(string id, BoardState? settings = null, GamepadMap? gamepad = null)
    {
        if (Find(id) is not AppProfile profile) return;
        Follow(profile, settings ?? profile.Settings, gamepad ?? profile.Gamepad);
        Save();
    }

    private void Follow(AppProfile profile, BoardState settings, GamepadMap gamepad)
    {
        Replace(profile with { Settings = settings, Gamepad = gamepad });
        foreach (AppProfile child in profiles.Where(p => p.Parent == profile.Id).ToList())
            Follow(child, child.Settings.Merge(profile.Settings, settings), child.Gamepad.Merge(profile.Gamepad, gamepad));
    }

    /// <summary>Takes over all settings of another profile, once.</summary>
    public void CopyFrom(string id, AppProfile source)
    {
        if (Find(id) is AppProfile target) Update(id, target.Settings.WithSettingsOf(source.Settings), source.Gamepad);
    }

    /// <summary>False when it would make a profile its own ancestor.</summary>
    public bool CanLink(string child, string parent)
    {
        int steps = 0;
        for (string? at = parent; at is not null; at = Find(at)?.Parent)
            if (at == child || ++steps > profiles.Count) return false;
        return true;
    }

    /// <summary>A newly linked profile takes all its parent's settings; one that changes parent keeps its own.</summary>
    public void Link(string child, string parent)
    {
        if (Find(child) is not AppProfile profile || Find(parent) is not AppProfile target || profile.Parent == parent || !CanLink(child, parent)) return;
        (BoardState settings, GamepadMap gamepad) = Find(profile.Parent) is AppProfile before
            ? (profile.Settings.Merge(before.Settings, target.Settings), profile.Gamepad.Merge(before.Gamepad, target.Gamepad))
            : (profile.Settings.WithSettingsOf(target.Settings), target.Gamepad);
        Replace(profile with { Parent = parent });
        Update(child, settings, gamepad);
    }

    /// <summary>The profile keeps the settings it has.</summary>
    public void Unlink(string id)
    {
        if (Find(id) is not { Parent: not null } profile) return;
        Replace(profile with { Parent = null });
        Save();
    }

    private void Replace(AppProfile profile) => profiles[profiles.FindIndex(p => p.Id == profile.Id)] = profile;

    private void Save()
    {
        if (path is null) { Notice?.Invoke("The saved profiles could not be read, so changes to profiles aren't being saved. Restart BetterAula to try again."); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Replaced in one go, so a crash can't leave half a file.
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(new Saved(HomeSlot, activeId, profiles)));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Notice?.Invoke("Could not save the profiles: " + error.Message); }
    }
}
