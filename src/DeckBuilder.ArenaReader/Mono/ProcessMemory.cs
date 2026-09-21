using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DeckBuilder.ArenaReader.Mono;

/// <summary>Read access to another process's memory.</summary>
public interface IProcessMemory
{
    /// <summary>Fills <paramref name="buffer"/> from <paramref name="address"/>; false when any part of the range cannot be read.</summary>
    bool TryRead(long address, Span<byte> buffer);
}

/// <summary>ReadProcessMemory through a handle opened for reading only.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsProcessMemory : IProcessMemory, IDisposable
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly SafeProcessHandle _handle;

    public WindowsProcessMemory(int processId)
    {
        _handle = OpenProcess(ProcessVmRead | ProcessQueryLimitedInformation, false, processId);
        if (_handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public unsafe bool TryRead(long address, Span<byte> buffer)
    {
        // The first 64 KB of an address space are never mapped: that is a null or garbage pointer.
        if (address < 0x10000) return false;
        fixed (byte* target = buffer)
            return ReadProcessMemory(_handle, (nint)address, target, buffer.Length, out var read) && read == buffer.Length;
    }

    public void Dispose() => _handle.Dispose();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool ReadProcessMemory(SafeProcessHandle process, nint address, byte* buffer, nint size, out nint read);
}
