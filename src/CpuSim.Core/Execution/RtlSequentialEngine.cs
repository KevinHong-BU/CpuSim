using CpuSim.Core.Hardware;

namespace CpuSim.Core.Execution;

public sealed record RtlInstructionDef(
    string Name,
    ulong Opcode,
    int OpcodeBits,
    IReadOnlyList<IMicroinstruction> ExecuteSequence
);

public sealed record RtlStepResult(
    bool Executed,
    bool Halted,
    string? InstructionName,
    ulong PcBefore,
    ulong RawInstruction
);

public sealed class RtlSequentialEngine
{
    private readonly IReadOnlyList<IMicroinstruction> _fetchSequence;
    private readonly IReadOnlyList<RtlInstructionDef> _instructions;
    private readonly Dictionary<ulong, RtlInstructionDef>? _fastDecodeTable;
    private readonly int _uniformOpcodeBits;
    private readonly ulong _uniformOpcodeMask;
    private readonly IReadOnlyList<ConditionBit> _haltBits;
    private readonly Register? _pc;
    private readonly CpuExecutionContext _ctx;

    public long InstructionsExecuted { get; private set; }
    public bool IsHalted => _ctx.Halted || _haltBits.Any(b => b.Value);

    public RtlSequentialEngine(
        IReadOnlyList<IMicroinstruction> fetchSequence,
        IReadOnlyList<RtlInstructionDef> instructions,
        IEnumerable<ConditionBit> conditionBits,
        Register? pc,
        CpuExecutionContext ctx)
    {
        _fetchSequence = fetchSequence;
        _instructions = instructions;
        _haltBits = conditionBits.Where(b => b.IsHaltBit).ToList();
        _pc = pc;
        _ctx = ctx;

        if (_instructions.Count > 0)
        {
            int firstBits = _instructions[0].OpcodeBits;
            if (_instructions.All(i => i.OpcodeBits == firstBits))
            {
                _uniformOpcodeBits = firstBits;
                _uniformOpcodeMask = firstBits >= 64 ? ulong.MaxValue : (1UL << firstBits) - 1;
                _fastDecodeTable = new Dictionary<ulong, RtlInstructionDef>(_instructions.Count);
                foreach (var inst in _instructions)
                    _fastDecodeTable.TryAdd(inst.Opcode, inst);
            }
        }
    }

    public RtlStepResult StepInstruction()
    {
        if (IsHalted)
            return new RtlStepResult(false, true, null, _pc?.RawValue ?? 0, 0);

        ulong pcBefore = _pc?.RawValue ?? 0;
        _ctx.EndOfCycle = false;
        _ctx.DecodeRequested = false;
        _ctx.DecodedIr = null;

        // 1. Fetch Sequence
        RunSequence(_fetchSequence, stopOnDecode: true);

        if (!_ctx.DecodeRequested || _ctx.DecodedIr is null)
            return new RtlStepResult(true, IsHalted, "FETCH_ONLY", pcBefore, 0);

        // 2. Decode IR (O(1) table lookup for uniform opcode width, linear fallback otherwise)
        ulong rawIr = _ctx.DecodedIr.RawValue;
        int irWidth = _ctx.DecodedIr.Width;
        RtlInstructionDef? matched = null;

        if (_fastDecodeTable is not null)
        {
            ulong opcodeVal = (rawIr >> (irWidth - _uniformOpcodeBits)) & _uniformOpcodeMask;
            _fastDecodeTable.TryGetValue(opcodeVal, out matched);
        }
        else
        {
            foreach (var inst in _instructions)
            {
                ulong mask = inst.OpcodeBits >= 64 ? ulong.MaxValue : (1UL << inst.OpcodeBits) - 1;
                ulong opcodeVal = (rawIr >> (irWidth - inst.OpcodeBits)) & mask;
                if (opcodeVal == inst.Opcode)
                {
                    matched = inst;
                    break;
                }
            }
        }

        if (matched is null)
        {
            _ctx.Halted = true;
            return new RtlStepResult(false, true, $"UNKNOWN(0x{rawIr:X4})", pcBefore, rawIr);
        }

        // 3. Execute Sequence
        RunSequence(matched.ExecuteSequence, stopOnDecode: false);
        InstructionsExecuted++;

        return new RtlStepResult(true, IsHalted, matched.Name, pcBefore, rawIr);
    }

    public int RunUntilHalt(int maxInstructions = 10000)
    {
        int count = 0;
        while (!IsHalted && count < maxInstructions)
        {
            var res = StepInstruction();
            if (!res.Executed) break;
            count++;
        }
        return count;
    }

    private void RunSequence(IReadOnlyList<IMicroinstruction> seq, bool stopOnDecode)
    {
        _ctx.MicroPc = 0;
        int guard = 0;
        while (_ctx.MicroPc >= 0 && _ctx.MicroPc < seq.Count && guard++ < 1000)
        {
            int cur = _ctx.MicroPc;
            _ctx.MicroPc = cur + 1;
            seq[cur].Execute(_ctx);

            if (stopOnDecode && _ctx.DecodeRequested) return;
            if (_ctx.EndOfCycle || IsHalted) return;
        }
    }
}
