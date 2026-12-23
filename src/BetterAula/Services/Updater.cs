using System.Diagnostics;

namespace BetterAula.Services;

/// <summary>
/// Swaps in a new build without anyone having to close the app first. The build leaves BetterAula.new.exe beside a running
/// BetterAula.exe. That file, started with --install, waits for the old app to close, copies itself over it and starts the result.
/// The running exe is never renamed or replaced: .NET still loads parts of itself from it.
/// </summary>
internal static class Updater
{
    private static readonly string Current = Environment.ProcessPath ?? "";
    private static readonly string Pending = Path.ChangeExtension(Current, ".new.exe");

    /// <summary>When a waiting build was opened by hand, the exe it should replace; otherwise null.</summary>
    public static string? OpenedDirectly => Current.EndsWith(".new.exe", StringComparison.OrdinalIgnoreCase) ? Current[..^".new.exe".Length] + ".exe" : null;

    public static bool Ready => File.Exists(Pending);

    /// <summary>Starts the waiting build, which takes over once this process has ended. False if it couldn't be started.</summary>
    public static bool HandOver(IEnumerable<string> arguments)
    {
        try { return Start(Pending, ["--install", Current, Environment.ProcessId.ToString(), .. arguments]); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    /// <summary>Runs in the new build: <c>--install &lt;exe to replace&gt; &lt;process to wait for&gt; [arguments for the new app]</c>.</summary>
    public static void Install(string target, string? oldProcess, IEnumerable<string> arguments)
    {
        if (oldProcess is not null) WaitFor(oldProcess);
        for (int attempt = 0; ; attempt++)
        {
            try { File.Copy(Current, target, true); break; }
            // The file can stay locked for a moment after its process ends, for example by a virus scanner.
            catch (Exception error) when (attempt < 20 && (error is IOException or UnauthorizedAccessException)) { Thread.Sleep(250); }
        }
        Start(target, ["--installed", Environment.ProcessId.ToString(), .. arguments]);
    }

    /// <summary>Runs in the replaced exe: removes the copy it came from.</summary>
    public static void Finish(string installer)
    {
        WaitFor(installer);
        for (int attempt = 0; attempt < 20 && Ready; attempt++)
        {
            try { File.Delete(Pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    private static void WaitFor(string process)
    {
        try { using Process other = Process.GetProcessById(int.Parse(process)); other.WaitForExit(15_000); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { /* Already gone. */ }
    }

    private static bool Start(string exe, IEnumerable<string> arguments)
    {
        ProcessStartInfo info = new(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using Process? started = Process.Start(info);
        return started is not null;
    }
}
