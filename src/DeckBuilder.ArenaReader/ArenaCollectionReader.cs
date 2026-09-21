using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using DeckBuilder.ArenaReader.Mono;

namespace DeckBuilder.ArenaReader;

public enum ArenaReadStatus
{
    /// <summary>The collection was read.</summary>
    Ok,
    /// <summary>MTG Arena is not running.</summary>
    NotRunning,
    /// <summary>Arena runs but has not loaded the collection yet (starting up, signing in).</summary>
    NotReady,
    /// <summary>Not on Windows, where the Arena client runs.</summary>
    NotSupported,
    /// <summary>The game's memory did not look as expected, for example after an Arena update.</summary>
    Unreadable,
}

/// <summary>The cards of the running Arena client: Arena card id (grpId) → copies owned.</summary>
public sealed record ArenaReadResult(ArenaReadStatus Status, IReadOnlyDictionary<int, int> Cards, string? Detail = null)
{
    /// <summary>English names of the cards, from Arena's card database; cards it does not know are missing.</summary>
    public IReadOnlyDictionary<int, string> Names { get; init; } = new Dictionary<int, string>();

    public static ArenaReadResult Failed(ArenaReadStatus status, string? detail = null) => new(status, new Dictionary<int, int>(), detail);
}

/// <summary>
/// Reads the card collection of a running MTG Arena client. Arena has not written the collection to its log since
/// 2021; the client keeps it in memory, where this reads it the way Arena trackers do, without changing anything in
/// the game. Windows only.
/// </summary>
public static class ArenaCollectionReader
{
    public const string ProcessName = "MTGA";
    public const string MonoModuleName = "mono-2.0-bdwgc.dll";

    public static ArenaReadResult Read()
    {
        if (!OperatingSystem.IsWindows()) return ArenaReadResult.Failed(ArenaReadStatus.NotSupported, "MTG Arena can only be read on Windows.");
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            return processes.Length == 0 ? ArenaReadResult.Failed(ArenaReadStatus.NotRunning) : Read(processes[0]);
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    [SupportedOSPlatform("windows")]
    private static ArenaReadResult Read(Process process)
    {
        try
        {
            var module = process.Modules.Cast<ProcessModule>()
                .FirstOrDefault(m => string.Equals(m.ModuleName, MonoModuleName, StringComparison.OrdinalIgnoreCase));
            if (module is null) return ArenaReadResult.Failed(ArenaReadStatus.NotReady, "Arena's runtime is not loaded yet.");
            using var memory = new WindowsProcessMemory(process.Id);
            var result = ArenaInventory.Read(memory, module.BaseAddress);
            // Arena quitting while it was read shows up as unreadable memory.
            if (result.Status == ArenaReadStatus.Unreadable && HasExited(process)) return ArenaReadResult.Failed(ArenaReadStatus.NotRunning);
            if (result.Status != ArenaReadStatus.Ok || Path.GetDirectoryName(process.MainModule?.FileName) is not { } installFolder) return result;
            return result with { Names = ArenaCardNames.Read(installFolder, result.Cards.Keys) };
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return HasExited(process) ? ArenaReadResult.Failed(ArenaReadStatus.NotRunning) : ArenaReadResult.Failed(ArenaReadStatus.Unreadable, e.Message);
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
