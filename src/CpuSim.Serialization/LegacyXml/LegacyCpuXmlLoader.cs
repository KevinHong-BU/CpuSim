using System.Xml;
using System.Xml.Linq;
using CpuSim.Core.Execution;
using CpuSim.Core.Hardware;
using CpuSim.Core.Microinstructions;

namespace CpuSim.Serialization.LegacyXml;

public sealed record LoadedFieldDto(
    string Id,
    string Name,
    string Type,
    int NumBits,
    bool IsSigned,
    long DefaultValue
);

public sealed record LoadedInstructionDto(
    string Name,
    ulong Opcode,
    string InstructionFormat,
    string AssemblyFormat,
    List<string> MicroRefs,
    string InstructionColors = ""
);

public sealed record LoadedMachineDto(
    string Name,
    bool IndexFromRight,
    Dictionary<string, Register> Registers,
    Dictionary<string, RegisterArray> RegisterArrays,
    Dictionary<string, ConditionBit> ConditionBits,
    Dictionary<string, FlatRam> Rams,
    Dictionary<string, LoadedFieldDto> Fields,
    Dictionary<string, IMicroinstruction> Microinstructions,
    Dictionary<string, long> GlobalEqus,
    List<string> FetchMicroRefs,
    List<LoadedInstructionDto> Instructions,
    Register? ProgramCounter
);

public sealed class LegacyCpuXmlLoader
{
    public LoadedMachineDto Load(string xmlPath)
    {
        string xmlContent = File.ReadAllText(xmlPath);
        return LoadFromXml(xmlContent);
    }

    public LoadedMachineDto LoadFromXml(string xmlContent)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore };
        using var sr = new StringReader(xmlContent);
        using var reader = XmlReader.Create(sr, settings);
        var doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new InvalidDataException("Empty .cpu XML file.");

        string machineName = (string?)root.Attribute("name") ?? "unnamed";
        bool indexFromRight = (bool?)root.Element("IndexingInfo")?.Attribute("indexFromRight") ?? false;

        // Pass 1: Fields, Registers, RegisterArrays, RAMs, Global EQUs
        var fields = new Dictionary<string, LoadedFieldDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in root.Elements("Field"))
        {
            string name = (string)el.Attribute("name")!;
            fields[name] = new LoadedFieldDto(
                Id: (string)el.Attribute("id")!,
                Name: name,
                Type: (string?)el.Attribute("type") ?? "required",
                NumBits: (int)el.Attribute("numBits")!,
                IsSigned: (bool?)el.Attribute("signed") ?? false,
                DefaultValue: (long?)el.Attribute("defaultValue") ?? 0L
            );
        }

        var registers = new Dictionary<string, Register>();
        foreach (var el in root.Elements("Register"))
        {
            string id = (string)el.Attribute("id")!;
            registers[id] = ParseRegister(el, indexFromRight);
        }

        var registerArrays = new Dictionary<string, RegisterArray>();
        foreach (var arrEl in root.Elements("RegisterArray"))
        {
            string arrId = (string)arrEl.Attribute("id")!;
            string arrName = (string)arrEl.Attribute("name")!;
            int arrWidth = (int)arrEl.Attribute("width")!;
            var children = arrEl.Elements("Register")
                                .Select(el => ParseRegister(el, indexFromRight))
                                .ToList();

            var regArray = new RegisterArray(arrId, arrName, arrWidth, children);
            registerArrays[arrId] = regArray;

            foreach (var child in children)
                registers.TryAdd(child.Id, child);
        }

        var rams = new Dictionary<string, FlatRam>();
        foreach (var el in root.Elements("RAM"))
        {
            string id = (string)el.Attribute("id")!;
            rams[id] = new FlatRam(
                id: id,
                name: (string)el.Attribute("name")!,
                length: (int)el.Attribute("length")!,
                cellSizeBits: (int?)el.Attribute("cellSize") ?? 8
            );
        }

        var globalEqus = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in root.Elements("EQU"))
        {
            string name = (string)el.Attribute("name")!;
            long val = (long)el.Attribute("value")!;
            globalEqus[name] = val;
        }

        // Pass 2: ConditionBits
        var condBits = new Dictionary<string, ConditionBit>();
        foreach (var el in root.Elements("ConditionBit"))
        {
            string id = (string)el.Attribute("id")!;
            string regRef = (string)el.Attribute("register")!;
            condBits[id] = new ConditionBit(
                id: id,
                name: (string)el.Attribute("name")!,
                target: registers[regRef],
                bitIndex: (int)el.Attribute("bit")!,
                isHaltBit: (bool?)el.Attribute("halt") ?? false
            );
        }

        // Pass 3: Microinstructions
        var micros = new Dictionary<string, IMicroinstruction>();

        foreach (var el in root.Elements("TransferRtoR"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new TransferRtoR(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("source")!], (int)el.Attribute("srcStartBit")!,
                registers[(string)el.Attribute("dest")!], (int)el.Attribute("destStartBit")!,
                (int)el.Attribute("numBits")!);
        }

        foreach (var el in root.Elements("TransferAtoR"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new TransferAtoR(
                id, (string)el.Attribute("name")!,
                registerArrays[(string)el.Attribute("source")!], (int)el.Attribute("srcStartBit")!,
                registers[(string)el.Attribute("dest")!], (int)el.Attribute("destStartBit")!,
                (int)el.Attribute("numBits")!,
                registers[(string)el.Attribute("index")!],
                (int?)el.Attribute("indexStart") ?? 0,
                (int?)el.Attribute("indexNumBits") ?? 3);
        }

        foreach (var el in root.Elements("TransferRtoA"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new TransferRtoA(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("source")!], (int)el.Attribute("srcStartBit")!,
                registerArrays[(string)el.Attribute("dest")!], (int)el.Attribute("destStartBit")!,
                (int)el.Attribute("numBits")!,
                registers[(string)el.Attribute("index")!],
                (int?)el.Attribute("indexStart") ?? 0,
                (int?)el.Attribute("indexNumBits") ?? 3);
        }

        foreach (var el in root.Elements("MemoryAccess"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new MemoryAccessMicro(
                id, (string)el.Attribute("name")!,
                (string)el.Attribute("direction")!,
                (string)el.Attribute("memory")!,
                registers[(string)el.Attribute("data")!],
                registers[(string)el.Attribute("address")!]);
        }

        foreach (var el in root.Elements("Arithmetic"))
        {
            string id = (string)el.Attribute("id")!;
            string? ovfRef = (string?)el.Attribute("overflowBit");
            string? cryRef = (string?)el.Attribute("carryBit");
            micros[id] = new ArithmeticMicro(
                id, (string)el.Attribute("name")!,
                (string)el.Attribute("type")!,
                registers[(string)el.Attribute("source1")!],
                registers[(string)el.Attribute("source2")!],
                registers[(string)el.Attribute("destination")!],
                ovfRef is not null && condBits.TryGetValue(ovfRef, out var ovf) ? ovf : null,
                cryRef is not null && condBits.TryGetValue(cryRef, out var cry) ? cry : null);
        }

        foreach (var el in root.Elements("Logical"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new LogicalMicro(
                id, (string)el.Attribute("name")!,
                (string)el.Attribute("type")!,
                registers[(string)el.Attribute("source1")!],
                registers[(string)el.Attribute("source2")!],
                registers[(string)el.Attribute("destination")!]);
        }

        foreach (var el in root.Elements("Shift"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new ShiftMicro(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("source")!],
                registers[(string)el.Attribute("destination")!],
                (string)el.Attribute("type")!,
                (string)el.Attribute("direction")!,
                (int)el.Attribute("distance")!);
        }

        foreach (var el in root.Elements("Increment"))
        {
            string id = (string)el.Attribute("id")!;
            string? ovfRef = (string?)el.Attribute("overflowBit");
            micros[id] = new IncrementMicro(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("register")!],
                (long)el.Attribute("delta")!,
                ovfRef is not null && condBits.TryGetValue(ovfRef, out var ovf) ? ovf : null);
        }

        foreach (var el in root.Elements("Set"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new SetMicro(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("register")!],
                (int)el.Attribute("start")!,
                (int)el.Attribute("numBits")!,
                unchecked((ulong)(long)el.Attribute("value")!));
        }

        foreach (var el in root.Elements("SetCondBit"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new SetCondBitMicro(
                id, (string)el.Attribute("name")!,
                condBits[(string)el.Attribute("bit")!],
                (int)el.Attribute("value")! != 0);
        }

        foreach (var el in root.Elements("Test"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new TestMicro(
                id, (string)el.Attribute("name")!,
                registers[(string)el.Attribute("register")!],
                (int)el.Attribute("start")!,
                (int)el.Attribute("numBits")!,
                (string)el.Attribute("comparison")!,
                (long)el.Attribute("value")!,
                (int)el.Attribute("omission")!);
        }

        foreach (var el in root.Elements("Branch"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new BranchMicro(id, (string)el.Attribute("name")!, (int)el.Attribute("amount")!);
        }

        foreach (var el in root.Elements("Decode"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new DecodeMicro(id, (string)el.Attribute("name")!, registers[(string)el.Attribute("ir")!]);
        }

        foreach (var el in root.Elements("IO"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new IoMicro(id, (string)el.Attribute("name")!, (string)el.Attribute("direction")!, registers[(string)el.Attribute("buffer")!]);
        }

        foreach (var el in root.Elements("End"))
        {
            string id = (string)el.Attribute("id")!;
            micros[id] = new EndMicro(id);
        }

        Register? pc = null;
        string? pcRef = (string?)root.Element("ProgramCounterInfo")?.Attribute("programCounter");
        if (pcRef is not null && registers.TryGetValue(pcRef, out var pcReg))
            pc = pcReg;

        var fetchRefs = root.Element("FetchSequence")?
            .Elements("Microinstruction")
            .Select(m => (string)m.Attribute("microRef")!)
            .ToList() ?? [];

        var instructions = root.Elements("MachineInstruction")
            .Select(mi => new LoadedInstructionDto(
                Name: (string)mi.Attribute("name")!,
                Opcode: Convert.ToUInt64((string)mi.Attribute("opcode")!, 16),
                InstructionFormat: (string)mi.Attribute("instructionFormat")!,
                AssemblyFormat: (string)mi.Attribute("assemblyFormat")!,
                MicroRefs: mi.Elements("Microinstruction")
                             .Select(m => (string)m.Attribute("microRef")!)
                             .ToList(),
                InstructionColors: (string?)mi.Attribute("instructionColors") ?? ""
            ))
            .ToList();

        return new LoadedMachineDto(
            machineName, indexFromRight, registers, registerArrays,
            condBits, rams, fields, micros, globalEqus, fetchRefs, instructions, pc);
    }

    private static Register ParseRegister(XElement el, bool indexFromRight)
        => new(
            id: (string)el.Attribute("id")!,
            name: (string)el.Attribute("name")!,
            width: (int)el.Attribute("width")!,
            initialValue: unchecked((ulong)(long)el.Attribute("initialValue")!),
            readOnly: (bool?)el.Attribute("readOnly") ?? false,
            indexFromRight: indexFromRight
        );
}
