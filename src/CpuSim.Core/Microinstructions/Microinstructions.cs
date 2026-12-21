using CpuSim.Core.Execution;
using CpuSim.Core.Hardware;

namespace CpuSim.Core.Microinstructions;

public sealed class TransferRtoR(
    string id, string name,
    Register source, int srcStartBit,
    Register dest, int destStartBit, int numBits) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        ulong val = source.ReadSlice(srcStartBit, numBits);
        dest.WriteSlice(destStartBit, numBits, val);
    }
}

public sealed class TransferAtoR(
    string id, string name,
    RegisterArray source, int srcStartBit,
    Register dest, int destStartBit, int numBits,
    Register indexReg, int indexStart, int indexNumBits) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        int idx = (int)indexReg.ReadSlice(indexStart, indexNumBits);
        ulong val = source[idx].ReadSlice(srcStartBit, numBits);
        dest.WriteSlice(destStartBit, numBits, val);
    }
}

public sealed class TransferRtoA(
    string id, string name,
    Register source, int srcStartBit,
    RegisterArray dest, int destStartBit, int numBits,
    Register indexReg, int indexStart, int indexNumBits) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        int idx = (int)indexReg.ReadSlice(indexStart, indexNumBits);
        ulong val = source.ReadSlice(srcStartBit, numBits);
        dest[idx].WriteSlice(destStartBit, numBits, val);
    }
}

public sealed class MemoryAccessMicro(
    string id, string name,
    string direction, string memoryId,
    Register dataReg, Register addressReg) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        var mem = ctx.Memories[memoryId];
        ulong addr = addressReg.RawValue;
        if (direction.Equals("read", StringComparison.OrdinalIgnoreCase))
        {
            var res = mem.Read(addr, dataReg.Width);
            dataReg.RawValue = res.Data;
        }
        else
        {
            mem.Write(addr, dataReg.Width, dataReg.RawValue);
        }
    }
}

public sealed class ArithmeticMicro(
    string id, string name,
    string opType,
    Register source1, Register source2, Register dest,
    ConditionBit? overflowBit, ConditionBit? carryBit) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        long a = source1.SignedValue;
        long b = source2.SignedValue;
        long result = opType.ToUpperInvariant() switch
        {
            "ADD" => unchecked(a + b),
            "SUBTRACT" => unchecked(a - b),
            "MULTIPLY" => unchecked(a * b),
            "DIVIDE" => b == 0 ? throw new DivideByZeroException("Division by zero in CPU ALU.") : a / b,
            _ => throw new NotSupportedException($"Unsupported arithmetic op: {opType}")
        };

        dest.RawValue = unchecked((ulong)result);

        if (overflowBit is not null)
        {
            long min = dest.Width == 64 ? long.MinValue : -(1L << (dest.Width - 1));
            long max = dest.Width == 64 ? long.MaxValue : (1L << (dest.Width - 1)) - 1;
            overflowBit.Value = result < min || result > max;
        }

        if (carryBit is not null && opType.Equals("ADD", StringComparison.OrdinalIgnoreCase))
        {
            ulong ua = source1.RawValue;
            ulong ub = source2.RawValue;
            ulong limit = dest.Width == 64 ? ulong.MaxValue : (1UL << dest.Width) - 1;
            carryBit.Value = (ua + ub) > limit;
        }
    }
}

public sealed class LogicalMicro(
    string id, string name,
    string opType,
    Register source1, Register source2, Register dest) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        ulong a = source1.RawValue;
        ulong b = source2.RawValue;
        dest.RawValue = opType.ToUpperInvariant() switch
        {
            "AND" => a & b,
            "OR" => a | b,
            "NAND" => ~(a & b),
            "NOR" => ~(a | b),
            "XOR" => a ^ b,
            "NOT" => ~a,
            _ => throw new NotSupportedException($"Unsupported logical op: {opType}")
        };
    }
}

public sealed class ShiftMicro(
    string id, string name,
    Register source, Register dest,
    string shiftType, string direction, int distance) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        int w = dest.Width;
        ulong mask = w == 64 ? ulong.MaxValue : (1UL << w) - 1;
        ulong val = source.RawValue & mask;
        int d = distance % w;

        bool isLeft = direction.Equals("left", StringComparison.OrdinalIgnoreCase);
        ulong res = shiftType.ToLowerInvariant() switch
        {
            "logical" => isLeft ? (val << d) & mask : (val >> d) & mask,
            "arithmetic" => isLeft
                ? (val << d) & mask
                : unchecked((ulong)(source.SignedValue >> d)) & mask,
            "cyclic" => isLeft
                ? ((val << d) | (val >> (w - d))) & mask
                : ((val >> d) | (val << (w - d))) & mask,
            _ => val
        };
        dest.RawValue = res;
    }
}

public sealed class IncrementMicro(
    string id, string name,
    Register register, long delta,
    ConditionBit? overflowBit) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        long next = unchecked(register.SignedValue + delta);
        register.RawValue = unchecked((ulong)next);
        if (overflowBit is not null && overflowBit.IsHaltBit == false)
        {
            long max = register.Width == 64 ? long.MaxValue : (1L << (register.Width - 1)) - 1;
            long min = register.Width == 64 ? long.MinValue : -(1L << (register.Width - 1));
            overflowBit.Value = next > max || next < min;
        }
    }
}

public sealed class SetMicro(
    string id, string name,
    Register register, int start, int numBits, ulong value) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx) => register.WriteSlice(start, numBits, value);
}

public sealed class SetCondBitMicro(
    string id, string name,
    ConditionBit bit, bool value) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        bit.Value = value;
        if (bit.IsHaltBit && value)
            ctx.Halted = true;
    }
}

public sealed class TestMicro(
    string id, string name,
    Register register, int start, int numBits,
    string comparison, long value, int omission) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        ulong raw = register.ReadSlice(start, numBits);
        long signed = numBits == 64
            ? unchecked((long)raw)
            : (unchecked((long)(raw << (64 - numBits))) >> (64 - numBits));

        bool matched = comparison.ToUpperInvariant() switch
        {
            "EQ" => signed == value,
            "NE" => signed != value,
            "LT" => signed < value,
            "GT" => signed > value,
            "LE" => signed <= value,
            "GE" => signed >= value,
            _ => false
        };

        if (matched)
            ctx.MicroPc += omission;
    }
}

public sealed class BranchMicro(string id, string name, int amount) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx) => ctx.MicroPc += amount;
}

public sealed class DecodeMicro(string id, string name, Register ir) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        ctx.DecodedIr = ir;
        ctx.DecodeRequested = true;
    }
}

public sealed class IoMicro(
    string id, string name,
    string direction, Register buffer) : IMicroinstruction
{
    public string Id => id;
    public string Name => name;

    public void Execute(CpuExecutionContext ctx)
    {
        if (direction.Equals("input", StringComparison.OrdinalIgnoreCase))
            buffer.RawValue = unchecked((ulong)ctx.IoChannel.ReadInteger());
        else
            ctx.IoChannel.WriteInteger(buffer.SignedValue);
    }
}

public sealed class EndMicro(string id) : IMicroinstruction
{
    public string Id => id;
    public string Name => "End";

    public void Execute(CpuExecutionContext ctx) => ctx.EndOfCycle = true;
}
