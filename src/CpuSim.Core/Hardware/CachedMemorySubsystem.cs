using System.Numerics;

namespace CpuSim.Core.Hardware;

public enum WritePolicy { WriteThrough, WriteBack }
public enum WriteAllocatePolicy { WriteAllocate, NoWriteAllocate }
public enum ReplacementPolicyType { Lru, Fifo }

public sealed record CacheConfig(
    string Name,
    int TotalSizeBytes,
    int BlockSizeBytes,
    int Associativity,
    int HitLatencyCycles,
    WritePolicy WritePolicy,
    WriteAllocatePolicy WriteAllocatePolicy,
    ReplacementPolicyType ReplacementPolicy
);

public sealed class CacheStats
{
    public long ReadHits { get; set; }
    public long ReadMisses { get; set; }
    public long WriteHits { get; set; }
    public long WriteMisses { get; set; }
    public long WriteBacks { get; set; }
    public long TotalStallCycles { get; set; }

    public long TotalAccesses => ReadHits + ReadMisses + WriteHits + WriteMisses;
    public long TotalMisses => ReadMisses + WriteMisses;
    public double MissRate => TotalAccesses == 0 ? 0.0 : (double)TotalMisses / TotalAccesses;

    public void Reset()
    {
        ReadHits = ReadMisses = WriteHits = WriteMisses = WriteBacks = TotalStallCycles = 0;
    }
}

public sealed class CachedMemorySubsystem : IMemorySubsystem
{
    private sealed class CacheLine
    {
        public bool Valid;
        public bool Dirty;
        public ulong Tag;
        public long LastAccessTick;
        public long InsertedTick;
    }

    public string Id { get; }
    public string Name => _config.Name;
    public int CellSizeBits => _lower.CellSizeBits;
    public int AddressableCells => _lower.AddressableCells;
    public CacheStats Stats { get; } = new();

    private readonly IMemorySubsystem _lower;
    private readonly CacheConfig _config;
    private readonly CacheLine[][] _sets;
    private readonly int _offsetBits;
    private readonly int _indexBits;
    private readonly ulong _indexMask;
    private long _accessTick;

    public CachedMemorySubsystem(string id, IMemorySubsystem lower, CacheConfig config)
    {
        Id = id;
        _lower = lower;
        _config = config;

        int numBlocks = config.TotalSizeBytes / config.BlockSizeBytes;
        int assoc = config.Associativity == 0 ? numBlocks : config.Associativity;
        int numSets = numBlocks / assoc;

        _offsetBits = BitOperations.Log2((uint)config.BlockSizeBytes);
        _indexBits = BitOperations.Log2((uint)numSets);
        _indexMask = numSets == 1 ? 0UL : (1UL << _indexBits) - 1;

        _sets = new CacheLine[numSets][];
        for (int s = 0; s < numSets; s++)
        {
            _sets[s] = new CacheLine[assoc];
            for (int w = 0; w < assoc; w++)
                _sets[s][w] = new CacheLine();
        }
    }

    public MemoryAccessResult Read(ulong address, int bitWidth)
    {
        _accessTick++;
        var (setIdx, tag) = Decompose(address);
        var set = _sets[setIdx];

        foreach (var line in set)
        {
            if (line.Valid && line.Tag == tag)
            {
                line.LastAccessTick = _accessTick;
                Stats.ReadHits++;
                Stats.TotalStallCycles += _config.HitLatencyCycles;
                ulong val = _lower.Read(address, bitWidth).Data;
                return new MemoryAccessResult(val, _config.HitLatencyCycles, IsHit: true, CausedWriteBack: false);
            }
        }

        // Read Miss
        Stats.ReadMisses++;
        var victim = SelectVictim(set);
        int stall = _config.HitLatencyCycles;
        bool wb = false;

        if (victim.Valid && victim.Dirty && _config.WritePolicy == WritePolicy.WriteBack)
        {
            // _lower is kept coherent on Write(); account for write-back latency without corrupting RAM data.
            int wbLatency = _lower is FlatRam flat ? flat.AccessLatencyCycles : 1;
            stall += wbLatency;
            Stats.WriteBacks++;
            wb = true;
        }

        var lowerRead = _lower.Read(address, bitWidth);
        stall += lowerRead.StallCycles;
        Stats.TotalStallCycles += stall;

        victim.Valid = true;
        victim.Dirty = false;
        victim.Tag = tag;
        victim.InsertedTick = _accessTick;
        victim.LastAccessTick = _accessTick;

        return new MemoryAccessResult(lowerRead.Data, stall, IsHit: false, CausedWriteBack: wb);
    }

    public MemoryAccessResult Write(ulong address, int bitWidth, ulong value)
    {
        _accessTick++;
        var (setIdx, tag) = Decompose(address);
        var set = _sets[setIdx];

        foreach (var line in set)
        {
            if (line.Valid && line.Tag == tag)
            {
                line.LastAccessTick = _accessTick;
                Stats.WriteHits++;
                if (_config.WritePolicy == WritePolicy.WriteBack)
                {
                    line.Dirty = true;
                    _lower.Write(address, bitWidth, value);
                    Stats.TotalStallCycles += _config.HitLatencyCycles;
                    return new MemoryAccessResult(value, _config.HitLatencyCycles, IsHit: true, CausedWriteBack: false);
                }

                var wt = _lower.Write(address, bitWidth, value);
                int wtStall = _config.HitLatencyCycles + wt.StallCycles;
                Stats.TotalStallCycles += wtStall;
                return new MemoryAccessResult(value, wtStall, IsHit: true, CausedWriteBack: false);
            }
        }

        // Write Miss
        Stats.WriteMisses++;
        if (_config.WriteAllocatePolicy == WriteAllocatePolicy.NoWriteAllocate)
        {
            var direct = _lower.Write(address, bitWidth, value);
            Stats.TotalStallCycles += direct.StallCycles;
            return new MemoryAccessResult(value, direct.StallCycles, IsHit: false, CausedWriteBack: false);
        }

        var fill = Read(address, bitWidth);
        Stats.ReadMisses--;
        var writeRes = _lower.Write(address, bitWidth, value);
        if (_config.WritePolicy == WritePolicy.WriteBack)
        {
            var loaded = Array.Find(set, l => l.Valid && l.Tag == tag)!;
            loaded.Dirty = true;
            return new MemoryAccessResult(value, fill.StallCycles, IsHit: false, CausedWriteBack: fill.CausedWriteBack);
        }
        return new MemoryAccessResult(value, fill.StallCycles + writeRes.StallCycles, IsHit: false, CausedWriteBack: fill.CausedWriteBack);
    }

    private (int SetIndex, ulong Tag) Decompose(ulong address)
    {
        int setIdx = (int)((address >> _offsetBits) & _indexMask);
        ulong tag = address >> (_offsetBits + _indexBits);
        return (setIdx, tag);
    }

    private ulong ReconstructBlockAddress(ulong tag, int setIdx)
        => ((tag << _indexBits) | (ulong)(uint)setIdx) << _offsetBits;

    private CacheLine SelectVictim(CacheLine[] set)
    {
        foreach (var line in set)
            if (!line.Valid) return line;

        return _config.ReplacementPolicy == ReplacementPolicyType.Lru
            ? set.MinBy(l => l.LastAccessTick)!
            : set.MinBy(l => l.InsertedTick)!;
    }

    public void Reset()
    {
        foreach (var set in _sets)
            foreach (var line in set)
                line.Valid = line.Dirty = false;
        Stats.Reset();
        _lower.Reset();
    }
}
