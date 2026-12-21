namespace CpuSim.Core.Hardware;

public interface IHardwareModule
{
    string Id { get; }
    string Name { get; }
    void Reset();
}

public sealed class Register : IHardwareModule
{
    public string Id { get; }
    public string Name { get; }
    public int Width { get; }
    public ulong InitialValue { get; }
    public bool ReadOnly { get; }
    public bool IndexFromRight { get; }

    private ulong _value;
    private readonly ulong _mask;

    public Register(
        string id,
        string name,
        int width,
        ulong initialValue = 0,
        bool readOnly = false,
        bool indexFromRight = false)
    {
        if (width is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(width), "Register width must be between 1 and 64 bits.");

        Id = id;
        Name = name;
        Width = width;
        InitialValue = initialValue;
        ReadOnly = readOnly;
        IndexFromRight = indexFromRight;
        _mask = width == 64 ? ulong.MaxValue : (1UL << width) - 1;
        _value = initialValue & _mask;
    }

    public ulong RawValue
    {
        get => _value;
        set
        {
            if (!ReadOnly)
                _value = value & _mask;
        }
    }

    public long SignedValue => Width == 64
        ? unchecked((long)_value)
        : (unchecked((long)(_value << (64 - Width))) >> (64 - Width));

    public double FloatValue
    {
        get => Width == 32
            ? BitConverter.Int32BitsToSingle(unchecked((int)_value))
            : BitConverter.Int64BitsToDouble(unchecked((long)_value));
        set
        {
            if (ReadOnly) return;
            _value = Width == 32
                ? unchecked((uint)BitConverter.SingleToInt32Bits((float)value)) & _mask
                : unchecked((ulong)BitConverter.DoubleToInt64Bits(value)) & _mask;
        }
    }

    public ulong ReadSlice(int startBit, int numBits)
    {
        int shift = IndexFromRight ? startBit : (Width - startBit - numBits);
        ulong sliceMask = numBits == 64 ? ulong.MaxValue : (1UL << numBits) - 1;
        return (_value >> shift) & sliceMask;
    }

    public void WriteSlice(int startBit, int numBits, ulong value)
    {
        if (ReadOnly) return;
        int shift = IndexFromRight ? startBit : (Width - startBit - numBits);
        ulong sliceMask = numBits == 64 ? ulong.MaxValue : (1UL << numBits) - 1;
        _value = (_value & ~(sliceMask << shift)) | ((value & sliceMask) << shift);
        _value &= _mask;
    }

    public void Reset() => _value = InitialValue & _mask;
}

public sealed class RegisterArray : IHardwareModule
{
    public string Id { get; }
    public string Name { get; }
    public int Length => _registers.Length;
    public int Width { get; }

    private readonly Register[] _registers;

    public RegisterArray(string id, string name, int length, int width, bool indexFromRight = false)
    {
        Id = id;
        Name = name;
        Width = width;
        _registers = new Register[length];
        for (int i = 0; i < length; i++)
            _registers[i] = new Register($"{id}[{i}]", $"{name}[{i}]", width, 0, false, indexFromRight);
    }

    public RegisterArray(string id, string name, int width, IEnumerable<Register> registers)
    {
        Id = id;
        Name = name;
        Width = width;
        _registers = registers.ToArray();
    }

    public IReadOnlyList<Register> Elements => _registers;

    public Register this[int index] => _registers[index];

    public void Reset()
    {
        foreach (var r in _registers) r.Reset();
    }
}

public sealed class ConditionBit : IHardwareModule
{
    public string Id { get; }
    public string Name { get; }
    public Register Target { get; }
    public int BitIndex { get; }
    public bool IsHaltBit { get; }

    public ConditionBit(string id, string name, Register target, int bitIndex, bool isHaltBit)
    {
        Id = id;
        Name = name;
        Target = target;
        BitIndex = bitIndex;
        IsHaltBit = isHaltBit;
    }

    public bool Value
    {
        get => Target.ReadSlice(BitIndex, 1) != 0;
        set => Target.WriteSlice(BitIndex, 1, value ? 1UL : 0UL);
    }

    public void Reset() => Value = false;
}
