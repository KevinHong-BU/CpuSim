using CpuSim.Core.Hardware;

namespace CpuSim.Core.Execution;

public interface IIOChannel
{
    long ReadInteger();
    void WriteInteger(long value);
}

public sealed class StringIOChannel : IIOChannel
{
    private readonly Queue<long> _inputs;
    public List<long> Outputs { get; } = [];

    public StringIOChannel(IEnumerable<long> inputs) => _inputs = new Queue<long>(inputs);

    public long ReadInteger() => _inputs.Count > 0
        ? _inputs.Dequeue()
        : 0;

    public void WriteInteger(long value) => Outputs.Add(value);
}

public sealed class CallbackIOChannel : IIOChannel
{
    private readonly Func<long> _onRead;
    private readonly Action<long> _onWrite;

    public CallbackIOChannel(Func<long> onRead, Action<long> onWrite)
    {
        _onRead = onRead;
        _onWrite = onWrite;
    }

    public long ReadInteger() => _onRead();
    public void WriteInteger(long value) => _onWrite(value);
}

public interface IMicroinstruction
{
    string Id { get; }
    string Name { get; }
    void Execute(CpuExecutionContext ctx);
}

public sealed class CpuExecutionContext
{
    public IIOChannel IoChannel { get; }
    public Dictionary<string, IMemorySubsystem> Memories { get; }
    public int MicroPc { get; set; }
    public bool Halted { get; set; }
    public bool EndOfCycle { get; set; }
    public Register? DecodedIr { get; set; }
    public bool DecodeRequested { get; set; }

    public CpuExecutionContext(IIOChannel ioChannel, Dictionary<string, IMemorySubsystem>? memories = null)
    {
        IoChannel = ioChannel;
        Memories = memories ?? new Dictionary<string, IMemorySubsystem>();
    }
}
