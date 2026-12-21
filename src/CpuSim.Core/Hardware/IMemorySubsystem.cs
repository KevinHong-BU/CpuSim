namespace CpuSim.Core.Hardware;

public readonly record struct MemoryAccessResult(
    ulong Data,
    int StallCycles,
    bool IsHit,
    bool CausedWriteBack
);

public interface IMemorySubsystem : IHardwareModule
{
    int CellSizeBits { get; }
    int AddressableCells { get; }
    MemoryAccessResult Read(ulong address, int bitWidth);
    MemoryAccessResult Write(ulong address, int bitWidth, ulong value);
}

public sealed class FlatRam : IMemorySubsystem
{
    public string Id { get; }
    public string Name { get; }
    public int CellSizeBits { get; }
    public int AddressableCells => _cells.Length;
    public int AccessLatencyCycles { get; }

    private readonly byte[] _cells;

    public FlatRam(string id, string name, int length, int cellSizeBits = 8, int accessLatencyCycles = 1)
    {
        if (cellSizeBits != 8)
            throw new NotSupportedException("FlatRam currently supports 8-bit cells.");

        Id = id;
        Name = name;
        CellSizeBits = cellSizeBits;
        AccessLatencyCycles = accessLatencyCycles;
        _cells = new byte[length];
    }

    public void LoadImage(byte[] image, int startAddress = 0)
    {
        if (startAddress + image.Length > _cells.Length)
            throw new ArgumentOutOfRangeException(nameof(image), "Image exceeds RAM capacity.");
        Array.Copy(image, 0, _cells, startAddress, image.Length);
    }

    public MemoryAccessResult Read(ulong address, int bitWidth)
    {
        int bytes = (bitWidth + 7) / 8;
        if (address > (ulong)_cells.Length || (ulong)bytes > (ulong)_cells.Length - address)
            throw new InvalidOperationException($"RAM '{Name}' read out of bounds: address=0x{address:X}, bytes={bytes}, capacity={_cells.Length}.");

        int addr = (int)address;
        ulong value = 0;
        for (int i = 0; i < bytes; i++)
            value = (value << 8) | _cells[addr + i];
        return new MemoryAccessResult(value, AccessLatencyCycles, IsHit: true, CausedWriteBack: false);
    }

    public MemoryAccessResult Write(ulong address, int bitWidth, ulong value)
    {
        int bytes = (bitWidth + 7) / 8;
        if (address > (ulong)_cells.Length || (ulong)bytes > (ulong)_cells.Length - address)
            throw new InvalidOperationException($"RAM '{Name}' write out of bounds: address=0x{address:X}, bytes={bytes}, capacity={_cells.Length}.");

        int addr = (int)address;
        for (int i = bytes - 1; i >= 0; i--)
        {
            _cells[addr + i] = (byte)(value & 0xFF);
            value >>= 8;
        }
        return new MemoryAccessResult(value, AccessLatencyCycles, IsHit: true, CausedWriteBack: false);
    }

    public void Reset() => Array.Clear(_cells);
}
