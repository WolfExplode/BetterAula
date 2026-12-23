namespace BetterAula.Services;

internal static class SafeFile
{
    /// <summary>Replaces the file in one go, so a crash can't leave half of it. Creates its folder if needed.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }
}
