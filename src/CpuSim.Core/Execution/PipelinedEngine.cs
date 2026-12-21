using CpuSim.Core.Hardware;

namespace CpuSim.Core.Execution;

public sealed record PipelineMetadata(
    IReadOnlySet<string> ReadRegs,
    IReadOnlySet<string> WriteRegs,
    bool IsLoad,
    bool IsStore,
    bool IsBranch
);

public sealed record PipelineToken(
    ulong Pc,
    ulong RawInstruction,
    string? InstructionName,
    PipelineMetadata? Meta,
    bool IsBubble,
    bool BranchTaken = false,
    ulong? BranchTarget = null
)
{
    public static PipelineToken Bubble { get; } = new(0, 0, null, null, IsBubble: true);
}

public sealed class PipelineLatch
{
    public PipelineToken Current { get; private set; } = PipelineToken.Bubble;
    public PipelineToken Next { get; set; } = PipelineToken.Bubble;
    public void Commit() => Current = Next;
    public void Reset() => Current = Next = PipelineToken.Bubble;
}

public sealed class PipelinedEngine
{
    private readonly IMemorySubsystem _iMem;
    private readonly IMemorySubsystem _dMem;
    private readonly Register _pc;
    private readonly int _instructionStepBytes;

    public PipelineLatch IfId { get; } = new();
    public PipelineLatch IdEx { get; } = new();
    public PipelineLatch ExMem { get; } = new();
    public PipelineLatch MemWb { get; } = new();
    public PipelineLatch WbStage { get; } = new();

    // 5-stage logical stage views (IF -> ID -> EX -> MEM -> WB)
    public PipelineToken StageIf => IfId.Current;
    public PipelineToken StageId => IdEx.Current;
    public PipelineToken StageEx => ExMem.Current;
    public PipelineToken StageMem => MemWb.Current;
    public PipelineToken StageWb => WbStage.Current;

    public long CycleCount { get; private set; }
    public long RetiredInstructions { get; private set; }
    public long StallCycles { get; private set; }
    public long FlushCount { get; private set; }
    public bool HasActiveTokens =>
        !IfId.Current.IsBubble || !IdEx.Current.IsBubble || !ExMem.Current.IsBubble || !MemWb.Current.IsBubble || !WbStage.Current.IsBubble;

    private int _ifStallRemaining;
    private int _memStallRemaining;

    public PipelinedEngine(IMemorySubsystem iMem, IMemorySubsystem dMem, Register pc, int instructionStepBytes = 2)
    {
        _iMem = iMem;
        _dMem = dMem;
        _pc = pc;
        _instructionStepBytes = instructionStepBytes;
    }

    public void Tick(Func<ulong, (string Name, PipelineMetadata Meta)> decoder, bool stopFetching = false)
    {
        CycleCount++;

        if (_memStallRemaining > 0)
        {
            _memStallRemaining--;
            StallCycles++;
            return;
        }

        bool loadUseHazard = !IdEx.Current.IsBubble
            && IdEx.Current.Meta is { IsLoad: true } exMeta
            && !IfId.Current.IsBubble
            && IfId.Current.Meta is { } idMeta
            && idMeta.ReadRegs.Overlaps(exMeta.WriteRegs);

        // [WB]
        var wbToken = MemWb.Current;
        if (!wbToken.IsBubble)
            RetiredInstructions++;
        WbStage.Next = wbToken;

        // [MEM]
        var memToken = ExMem.Current;
        if (!memToken.IsBubble && memToken.Meta is { } m && (m.IsLoad || m.IsStore))
        {
            var res = m.IsLoad
                ? _dMem.Read(memToken.Pc, 16)
                : _dMem.Write(memToken.Pc, 16, 0);
            if (res.StallCycles > 1)
            {
                _memStallRemaining = res.StallCycles - 1;
                StallCycles++;
                return;
            }
        }
        MemWb.Next = memToken;

        // [EX]
        var exToken = IdEx.Current;
        bool branchMispredict = !exToken.IsBubble && exToken.BranchTaken && exToken.BranchTarget.HasValue;
        ExMem.Next = exToken;

        if (branchMispredict)
        {
            FlushCount++;
            IdEx.Next = PipelineToken.Bubble;
            IfId.Next = PipelineToken.Bubble;
            _pc.RawValue = exToken.BranchTarget!.Value;
            CommitAll();
            return;
        }

        // [ID]
        if (loadUseHazard)
        {
            StallCycles++;
            IdEx.Next = PipelineToken.Bubble;
            IfId.Next = IfId.Current;
            CommitAll();
            return;
        }
        IdEx.Next = IfId.Current;

        // [IF]
        if (stopFetching)
        {
            IfId.Next = PipelineToken.Bubble;
        }
        else if (_ifStallRemaining > 0)
        {
            _ifStallRemaining--;
            StallCycles++;
            IfId.Next = PipelineToken.Bubble;
        }
        else
        {
            ulong fetchPc = _pc.RawValue;
            if (fetchPc + (ulong)_instructionStepBytes > (ulong)_iMem.AddressableCells)
            {
                IfId.Next = PipelineToken.Bubble;
            }
            else
            {
                var fetchRes = _iMem.Read(fetchPc, _instructionStepBytes * 8);
                if (fetchRes.StallCycles > 1)
                {
                    _ifStallRemaining = fetchRes.StallCycles - 1;
                    StallCycles++;
                    IfId.Next = PipelineToken.Bubble;
                }
                else
                {
                    var (name, meta) = decoder(fetchRes.Data);
                    IfId.Next = new PipelineToken(fetchPc, fetchRes.Data, name, meta, IsBubble: false);
                    _pc.RawValue = fetchPc + (ulong)_instructionStepBytes;
                }
            }
        }

        CommitAll();
    }

    /// <summary>
    /// Advances the 5-stage pipeline using an externally traced instruction (from RtlSequentialEngine)
    /// without linearly drifting PC past RAM bounds. Returns true if the supplied token was consumed.
    /// </summary>
    public bool TickTrace(ulong pc, ulong rawInstruction, string name, PipelineMetadata meta, bool stopFetching = false)
    {
        CycleCount++;

        bool loadUseHazard = !IdEx.Current.IsBubble
            && IdEx.Current.Meta is { IsLoad: true } exMeta
            && !IfId.Current.IsBubble
            && IfId.Current.Meta is { } idMeta
            && idMeta.ReadRegs.Overlaps(exMeta.WriteRegs);

        // [WB]
        var wbToken = MemWb.Current;
        if (!wbToken.IsBubble)
            RetiredInstructions++;
        WbStage.Next = wbToken;

        // [MEM]
        MemWb.Next = ExMem.Current;

        // [EX]
        ExMem.Next = IdEx.Current;

        // [ID]
        if (loadUseHazard)
        {
            StallCycles++;
            IdEx.Next = PipelineToken.Bubble;
            IfId.Next = IfId.Current;
            CommitAll();
            return false; // Did not consume new instruction
        }
        IdEx.Next = IfId.Current;

        // [IF]
        if (stopFetching)
        {
            IfId.Next = PipelineToken.Bubble;
            CommitAll();
            return false;
        }

        IfId.Next = new PipelineToken(pc, rawInstruction, name, meta, IsBubble: false);
        CommitAll();
        return true;
    }

    public int Drain(int maxCycles = 10)
    {
        int cycles = 0;
        var emptyMeta = new PipelineMetadata(new HashSet<string>(), new HashSet<string>(), false, false, false);
        while (HasActiveTokens && cycles < maxCycles)
        {
            Tick(_ => ("nop", emptyMeta), stopFetching: true);
            cycles++;
        }
        return cycles;
    }

    private void CommitAll()
    {
        WbStage.Commit();
        MemWb.Commit();
        ExMem.Commit();
        IdEx.Commit();
        IfId.Commit();
    }
}
