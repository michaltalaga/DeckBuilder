namespace DeckBuilder.ArenaReader.Mono;

/// <summary>Finds an exported function of a 64-bit module mapped into another process.</summary>
internal static class PeExports
{
    private const int PeSignature = 0x4550; // "PE\0\0"

    public static long Find(MonoMemory memory, long module, string name)
    {
        var headers = module + memory.Int32(module + 0x3C); // e_lfanew
        if (memory.Int32(headers) != PeSignature) throw new MonoReadException("The runtime module is not a PE image.");
        // IMAGE_NT_HEADERS64: signature, a 20-byte file header, then the optional header, whose first data
        // directory (at 0x70) is the export table.
        var exports = module + (uint)memory.Int32(headers + 0x18 + 0x70);
        var count = memory.Int32(exports + 0x18);
        var functions = module + (uint)memory.Int32(exports + 0x1C);
        var names = module + (uint)memory.Int32(exports + 0x20);
        var ordinals = module + (uint)memory.Int32(exports + 0x24);

        // Export names are sorted, so a binary search reads a dozen of them.
        int low = 0, high = count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var comparison = string.CompareOrdinal(memory.String(module + (uint)memory.Int32(names + 4L * middle)), name);
            if (comparison == 0) return module + (uint)memory.Int32(functions + 4L * memory.UInt16(ordinals + 2L * middle));
            if (comparison < 0) low = middle + 1;
            else high = middle - 1;
        }
        throw new MonoReadException($"The runtime module does not export {name}.");
    }
}
