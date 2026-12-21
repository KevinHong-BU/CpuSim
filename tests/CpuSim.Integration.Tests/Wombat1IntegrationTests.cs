using CpuSim.Assembler;
using CpuSim.Core.Execution;
using CpuSim.Core.Hardware;
using CpuSim.Serialization.LegacyXml;
using CpuSim.Serialization.Validation;
using Xunit;

namespace CpuSim.Integration.Tests;

public sealed class Wombat1IntegrationTests
{
    [Fact]
    public void Assemble_W1_0_ProducesExpectedMachineCodeAndSymbols()
    {
        string source = File.ReadAllText("SampleAssignments/W1-0.a");

        var opField = new FieldSpec("op", 4, IsSigned: false);
        var addrField = new FieldSpec("addr", 12, IsSigned: false);
        var unusedField = new FieldSpec("unused", 12, IsSigned: false, DefaultValue: 0);

        var wombatIsa = new[]
        {
            new InstructionSpec("stop",  0, [opField, unusedField], []),
            new InstructionSpec("load",  1, [opField, addrField],   [addrField]),
            new InstructionSpec("store", 2, [opField, addrField],   [addrField]),
            new InstructionSpec("read",  3, [opField, unusedField], []),
            new InstructionSpec("write", 4, [opField, unusedField], []),
            new InstructionSpec("add",   5, [opField, addrField],   [addrField]),
            new InstructionSpec("jump",  9, [opField, addrField],   [addrField]),
            new InstructionSpec("jmpn", 11, [opField, addrField],   [addrField]),
        };

        var assembler = new CpuSim.Assembler.Assembler(wombatIsa, cellSizeBits: 8);
        var program = assembler.Assemble(source);

        Assert.Equal(0,  program.Symbols["Start"]);
        Assert.Equal(10, program.Symbols["Done"]);
        Assert.Equal(16, program.Symbols["sum"]);
        Assert.Equal(18, program.Image.Length);

        // read -> opcode 3 (0x3000), jmpn Done -> opcode 11, addr 10 (0xB00A)
        Assert.Equal(0x30, program.Image[0]);
        Assert.Equal(0x00, program.Image[1]);
        Assert.Equal(0xB0, program.Image[2]);
        Assert.Equal(0x0A, program.Image[3]);
    }

    [Fact]
    public void LegacyXmlLoader_LoadsWombat1RegistersAndPc()
    {
        var loader = new LegacyCpuXmlLoader();
        var dto = loader.Load("SampleAssignments/Wombat1.cpu");

        Assert.Equal("Wombat1.cpu", dto.Name);
        Assert.NotNull(dto.ProgramCounter);
        Assert.Equal("pc", dto.ProgramCounter!.Name);
        Assert.Equal(12, dto.ProgramCounter.Width);
        Assert.Contains(dto.ConditionBits.Values, cb => cb.Name == "halt-bit" && cb.IsHaltBit);
        Assert.NotEmpty(dto.FetchMicroRefs);
        Assert.NotEmpty(dto.Instructions);
    }

    [Fact]
    public void CachedMemorySubsystem_TracksHitsMissesAndWriteBack()
    {
        var ram = new FlatRam("ram0", "MainRAM", length: 256, cellSizeBits: 8, accessLatencyCycles: 10);
        var cache = new CachedMemorySubsystem("l1", ram, new CacheConfig(
            Name: "L1D",
            TotalSizeBytes: 32,
            BlockSizeBytes: 16,
            Associativity: 1,
            HitLatencyCycles: 1,
            WritePolicy: WritePolicy.WriteBack,
            WriteAllocatePolicy: WriteAllocatePolicy.WriteAllocate,
            ReplacementPolicy: ReplacementPolicyType.Lru
        ));

        var r1 = cache.Read(0, 16);  // Cold Miss (1 + 10 = 11 cycles)
        var r2 = cache.Read(2, 16);  // Same 16B block -> Hit (1 cycle)
        var w1 = cache.Write(4, 16, 0x1234); // Hit, marks dirty
        var r3 = cache.Read(32, 16); // Conflict miss on set 0 -> triggers WriteBack!

        Assert.False(r1.IsHit);
        Assert.Equal(11, r1.StallCycles);
        Assert.True(r2.IsHit);
        Assert.Equal(1, r2.StallCycles);
        Assert.True(w1.IsHit);
        Assert.True(r3.CausedWriteBack);
        Assert.Equal(1, cache.Stats.WriteBacks);
    }

    [Fact]
    public void PipelinedEngine_InsertsStallOnLoadUseHazard()
    {
        var ram = new FlatRam("ram0", "RAM", length: 64, cellSizeBits: 8, accessLatencyCycles: 1);
        var pc = new Register("pc", "pc", 12, 0);
        var engine = new PipelinedEngine(ram, ram, pc, instructionStepBytes: 2);

        int fetchIdx = 0;
        (string, PipelineMetadata) Decoder(ulong _) => (fetchIdx++) switch
        {
            0 => ("load", new PipelineMetadata(new HashSet<string>(), new HashSet<string> { "acc" }, IsLoad: true, IsStore: false, IsBranch: false)),
            1 => ("add",  new PipelineMetadata(new HashSet<string> { "acc" }, new HashSet<string> { "acc" }, IsLoad: false, IsStore: false, IsBranch: false)),
            _ => ("nop",  new PipelineMetadata(new HashSet<string>(), new HashSet<string>(), IsLoad: false, IsStore: false, IsBranch: false))
        };

        for (int i = 0; i < 6; i++)
            engine.Tick(Decoder);

        Assert.Equal(6, engine.CycleCount);
        Assert.True(engine.StallCycles >= 1, "Load-Use hazard must trigger at least one stall cycle.");
    }

    [Fact]
    public void LegacyXmlLoader_LoadsRisc16RegisterArray_R0ThroughR7()
    {
        var loader = new LegacyCpuXmlLoader();
        var dto = loader.Load("SampleAssignments/Risc16.cpu");

        Assert.Equal("Risc16.cpu", dto.Name);
        Assert.Single(dto.RegisterArrays);
        var gpr = dto.RegisterArrays.Values.First();
        Assert.Equal("GPR", gpr.Name);
        Assert.Equal(8, gpr.Length);
        Assert.Equal("R0", gpr[0].Name);
        Assert.True(gpr[0].ReadOnly);
        Assert.Equal("R1", gpr[1].Name);
        Assert.Contains(dto.Registers.Values, r => r.Name == "R3");
    }

    [Fact]
    public void Execute_Risc16_Sum_Computes55InR2AndRamResult()
    {
        var loader = new LegacyCpuXmlLoader();
        var machine = loader.Load("SampleAssignments/Risc16.cpu");
        string source = File.ReadAllText("SampleAssignments/Risc16_Sum.a");

        var specs = machine.Instructions.Select(inst =>
        {
            var instFields = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            var asmFields = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            return new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields);
        }).ToList();

        var assembler = new CpuSim.Assembler.Assembler(specs, cellSizeBits: 8);
        var program = assembler.Assemble(source, machine.GlobalEqus);

        var ram = machine.Rams.Values.First();
        ram.LoadImage(program.Image, 0);

        var io = new StringIOChannel([]);
        var memMap = new Dictionary<string, IMemorySubsystem> { [ram.Id] = ram };
        var ctx = new CpuExecutionContext(io, memMap);

        var fetchSeq = machine.FetchMicroRefs.Select(r => machine.Microinstructions[r]).ToList();
        var rtlDefs = machine.Instructions.Select(i =>
        {
            string opName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return new RtlInstructionDef(i.Name, i.Opcode, machine.Fields[opName].NumBits,
                i.MicroRefs.Select(r => machine.Microinstructions[r]).ToList());
        }).ToList();

        var engine = new RtlSequentialEngine(fetchSeq, rtlDefs, machine.ConditionBits.Values, machine.ProgramCounter, ctx);
        int executed = engine.RunUntilHalt(maxInstructions: 500);

        Assert.True(engine.IsHalted);
        Assert.True(executed > 10);

        var gpr = machine.RegisterArrays.Values.First();
        Assert.Equal(55, gpr[2].SignedValue); // R2 == sum(1..10) == 55
        Assert.Single(io.Outputs);
        Assert.Equal(55, io.Outputs[0]);

        int resultAddr = program.Symbols["result"];
        Assert.Equal(55UL, ram.Read((ulong)resultAddr, 16).Data);
    }

    [Fact]
    public void PipelinedEngine_Drain_FlushesAllActiveTokensToBubble()
    {
        var ram = new FlatRam("ram0", "RAM", length: 64, cellSizeBits: 8, accessLatencyCycles: 1);
        var pc = new Register("pc", "pc", 12, 0);
        var engine = new PipelinedEngine(ram, ram, pc, instructionStepBytes: 2);
        var emptyMeta = new PipelineMetadata(new HashSet<string>(), new HashSet<string>(), false, false, false);

        engine.Tick(_ => ("add", emptyMeta));
        engine.Tick(_ => ("halt", emptyMeta));
        Assert.True(engine.HasActiveTokens);

        int drained = engine.Drain();
        Assert.False(engine.HasActiveTokens);
        Assert.Equal(5, drained);
    }

    [Fact]
    public void Execute_Wombat1_W1_0_ExecutesAddSumInOrderAndOutputs60()
    {
        var loader = new LegacyCpuXmlLoader();
        var machine = loader.Load("SampleAssignments/Wombat1.cpu");
        string source = File.ReadAllText("SampleAssignments/W1-0.a");

        var specs = machine.Instructions.Select(inst =>
        {
            var instFields = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            var asmFields = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            return new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields);
        }).ToList();

        var assembler = new CpuSim.Assembler.Assembler(specs, cellSizeBits: 8);
        var program = assembler.Assemble(source, machine.GlobalEqus);

        var ram = machine.Rams.Values.First();
        ram.LoadImage(program.Image, 0);

        var io = new StringIOChannel([10, 20, 30, -1]);
        var memMap = new Dictionary<string, IMemorySubsystem> { [ram.Id] = ram };
        var ctx = new CpuExecutionContext(io, memMap);

        var fetchSeq = machine.FetchMicroRefs.Select(r => machine.Microinstructions[r]).ToList();
        var rtlDefs = machine.Instructions.Select(i =>
        {
            string opName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return new RtlInstructionDef(i.Name, i.Opcode, machine.Fields[opName].NumBits,
                i.MicroRefs.Select(r => machine.Microinstructions[r]).ToList());
        }).ToList();

        var engine = new RtlSequentialEngine(fetchSeq, rtlDefs, machine.ConditionBits.Values, machine.ProgramCounter, ctx);

        // Verify first 5 instructions execute in exact order: read -> jmpn -> add -> store -> jump
        var s1 = engine.StepInstruction();
        var s2 = engine.StepInstruction();
        var s3 = engine.StepInstruction();
        var s4 = engine.StepInstruction();
        var s5 = engine.StepInstruction();

        Assert.Equal("read", s1.InstructionName);
        Assert.Equal("jmpn", s2.InstructionName);
        Assert.Equal("add", s3.InstructionName);
        Assert.Equal("store", s4.InstructionName);
        Assert.Equal("jump", s5.InstructionName);

        engine.RunUntilHalt(maxInstructions: 200);
        Assert.True(engine.IsHalted);
        Assert.Single(io.Outputs);
        Assert.Equal(60, io.Outputs[0]);
    }

    [Fact]
    public void Execute_Wombat1_Sum100_Runs805InstructionsWithPipelineTraceWithoutCrash()
    {
        var loader = new LegacyCpuXmlLoader();
        var machine = loader.Load("SampleAssignments/Wombat1.cpu");
        string source = @"
Loop:   load     n
        jmpz     Done
        add      sum
        store    sum
        load     n
        subtract one
        store    n
        jump     Loop
Done:   load     sum
        write
        stop
n:      .data 2 100
one:    .data 2 1
sum:    .data 2 0
";
        var specs = machine.Instructions.Select(inst =>
        {
            var instFields = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            var asmFields = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            return new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields);
        }).ToList();

        var assembler = new CpuSim.Assembler.Assembler(specs, cellSizeBits: 8);
        var program = assembler.Assemble(source, machine.GlobalEqus);

        var ram = machine.Rams.Values.First();
        ram.LoadImage(program.Image, 0);

        var io = new StringIOChannel([]);
        var memMap = new Dictionary<string, IMemorySubsystem> { [ram.Id] = ram };
        var ctx = new CpuExecutionContext(io, memMap);

        var fetchSeq = machine.FetchMicroRefs.Select(r => machine.Microinstructions[r]).ToList();
        var rtlDefs = machine.Instructions.Select(i =>
        {
            string opName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return new RtlInstructionDef(i.Name, i.Opcode, machine.Fields[opName].NumBits,
                i.MicroRefs.Select(r => machine.Microinstructions[r]).ToList());
        }).ToList();

        var engine = new RtlSequentialEngine(fetchSeq, rtlDefs, machine.ConditionBits.Values, machine.ProgramCounter, ctx);
        var pipePc = new Register("pipe_pc", "pipe_pc", 12, 0);
        var pipeline = new PipelinedEngine(ram, ram, pipePc, instructionStepBytes: 2);
        var emptyMeta = new PipelineMetadata(new HashSet<string>(), new HashSet<string>(), false, false, false);

        int count = 0;
        while (!engine.IsHalted && count < 2000)
        {
            var res = engine.StepInstruction();
            count++;
            pipeline.TickTrace(res.PcBefore, res.RawInstruction, res.InstructionName ?? "nop", emptyMeta);
        }

        Assert.True(engine.IsHalted);
        Assert.True(count > 800);
        Assert.Single(io.Outputs);
        Assert.Equal(5050, io.Outputs[0]);
    }

    [Fact]
    public void CpuDefinitionValidator_ValidatesWombat1AndRisc16_WithZeroErrors()
    {
        var validator = new CpuDefinitionValidator();

        var wRes = validator.ValidateXml(File.ReadAllText("SampleAssignments/Wombat1.cpu"));
        Assert.True(wRes.IsValid);
        Assert.Equal(0, wRes.ErrorCount);
        Assert.Equal(12, wRes.InstructionCount);

        var rRes = validator.ValidateXml(File.ReadAllText("SampleAssignments/Risc16.cpu"));
        Assert.True(rRes.IsValid);
        Assert.Equal(0, rRes.ErrorCount);
        Assert.Equal(16, rRes.InstructionCount);
    }

    [Fact]
    public void CpuDefinitionValidator_ValidatesMinimalTemplate_AndLoadsSuccessfully()
    {
        var validator = new CpuDefinitionValidator();
        string template = CpuDefinitionValidator.CreateMinimalTemplateXml("UnitTestCpu.cpu");

        var res = validator.ValidateXml(template);
        Assert.True(res.IsValid);
        Assert.Equal(0, res.ErrorCount);
        Assert.Equal(5, res.InstructionCount);

        var loader = new LegacyCpuXmlLoader();
        var loaded = loader.LoadFromXml(template);
        Assert.Equal("UnitTestCpu.cpu", loaded.Name);
        Assert.NotNull(loaded.ProgramCounter);
    }

    [Fact]
    public void CpuDefinitionValidator_DetectsBrokenIdRefBitWidthAndDuplicateOpcode()
    {
        string brokenXml = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<Machine name=""Broken.cpu"">
    <Field name=""op"" type=""required"" numBits=""4"" relativity=""absolute"" signed=""false"" defaultValue=""0"" id=""f_op"" />
    <Field name=""addr"" type=""required"" numBits=""12"" relativity=""absolute"" signed=""false"" defaultValue=""0"" id=""f_addr"" />
    <Field name=""short"" type=""required"" numBits=""8"" relativity=""absolute"" signed=""false"" defaultValue=""0"" id=""f_short"" />
    <Register name=""pc"" width=""12"" initialValue=""0"" readOnly=""false"" id=""r_pc"" />
    <RAM name=""Main"" length=""64"" cellSize=""8"" id=""ram0"" />
    <End id=""mi_end"" />
    <FetchSequence>
        <Microinstruction microRef=""non_existent_id"" />
    </FetchSequence>
    <MachineInstruction name=""inst1"" opcode=""1"" instructionFormat=""op addr"" assemblyFormat=""op addr"" instructionColors="""" assemblyColors="""">
        <Microinstruction microRef=""mi_end"" />
    </MachineInstruction>
    <MachineInstruction name=""inst2"" opcode=""1"" instructionFormat=""op short"" assemblyFormat=""op short"" instructionColors="""" assemblyColors="""">
        <Microinstruction microRef=""mi_end"" />
    </MachineInstruction>
    <ProgramCounterInfo programCounter=""r_pc"" />
</Machine>";

        var validator = new CpuDefinitionValidator();
        var res = validator.ValidateXml(brokenXml);

        Assert.False(res.IsValid);
        Assert.Contains(res.Issues, i => i.Category == "IDREF" && i.Severity == "ERROR");
        Assert.Contains(res.Issues, i => i.Category == "ISA" && i.Message.Contains("bit width"));
        Assert.Contains(res.Issues, i => i.Category == "ISA" && i.Message.Contains("Duplicate opcode"));
        Assert.Contains(res.Issues, i => i.Category == "Fetch" && i.Message.Contains("Decode"));
    }

    [Fact]
    public void Execute_Intel8085_Sum1To10_ValidatesAndOutputs55()
    {
        string xml = File.ReadAllText("SampleAssignments/Intel8085.cpu");
        var validator = new CpuDefinitionValidator();
        var vRes = validator.ValidateXml(xml);
        Assert.True(vRes.IsValid);
        Assert.Equal(0, vRes.ErrorCount);
        Assert.Equal(25, vRes.InstructionCount);

        var loader = new LegacyCpuXmlLoader();
        var machine = loader.LoadFromXml(xml);
        string source = File.ReadAllText("SampleAssignments/Intel8085_Sum.a");

        var specs = machine.Instructions.Select(inst =>
        {
            var instFields = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            var asmFields = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            return new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields);
        }).ToList();

        var assembler = new CpuSim.Assembler.Assembler(specs, cellSizeBits: 8);
        var program = assembler.Assemble(source, machine.GlobalEqus);

        var ram = machine.Rams.Values.First();
        ram.LoadImage(program.Image, 0);

        var io = new StringIOChannel([]);
        var memMap = new Dictionary<string, IMemorySubsystem> { [ram.Id] = ram };
        var ctx = new CpuExecutionContext(io, memMap);

        var fetchSeq = machine.FetchMicroRefs.Select(r => machine.Microinstructions[r]).ToList();
        var rtlDefs = machine.Instructions.Select(i =>
        {
            string opName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return new RtlInstructionDef(i.Name, i.Opcode, machine.Fields[opName].NumBits,
                i.MicroRefs.Select(r => machine.Microinstructions[r]).ToList());
        }).ToList();

        var engine = new RtlSequentialEngine(fetchSeq, rtlDefs, machine.ConditionBits.Values, machine.ProgramCounter, ctx);
        engine.RunUntilHalt(maxInstructions: 500);

        Assert.True(engine.IsHalted);
        Assert.Single(io.Outputs);
        Assert.Equal(55, io.Outputs[0]);

        var gpr = machine.RegisterArrays.Values.First();
        Assert.Equal(55, gpr[7].SignedValue); // A == 55

        int resultAddr = program.Symbols["result"];
        Assert.Equal(55UL, ram.Read((ulong)resultAddr, 8).Data);
    }

    [Fact]
    public void CpuDefinitionValidator_ValidatesMOS6502_WithZeroErrors()
    {
        string xml = File.ReadAllText("SampleAssignments/MOS6502.cpu");
        var validator = new CpuDefinitionValidator();
        var res = validator.ValidateXml(xml);

        Assert.True(res.IsValid);
        Assert.Equal(0, res.ErrorCount);
        Assert.Equal(36, res.InstructionCount);
    }

    [Theory]
    [InlineData("Wombat1.cpu",   "W1-0.a",               new long[] { 10, 20, 30, -1 }, 60)]
    [InlineData("Wombat1.cpu",   "Wombat1_Sum100.a",     new long[] { },                5050)]
    [InlineData("Wombat1.cpu",   "Wombat1_Factorial.a",  new long[] { },                720)]
    [InlineData("Risc16.cpu",    "Risc16_Sum.a",         new long[] { },                55)]
    [InlineData("Risc16.cpu",    "Risc16_Fibonacci.a",   new long[] { },                55)]
    [InlineData("Risc16.cpu",    "Risc16_BitShift.a",    new long[] { },                22)]
    [InlineData("Intel8085.cpu", "Intel8085_Sum.a",      new long[] { },                55)]
    [InlineData("Intel8085.cpu", "Intel8085_Multiply.a", new long[] { },                56)]
    [InlineData("Intel8085.cpu", "Intel8085_BitMask.a",  new long[] { },                63)]
    [InlineData("MOS6502.cpu",   "MOS6502_Sum.a",        new long[] { },                55)]
    [InlineData("MOS6502.cpu",   "MOS6502_Fibonacci.a",  new long[] { },                55)]
    [InlineData("MOS6502.cpu",   "MOS6502_Multiply.a",   new long[] { },                54)]
    [InlineData("ZilogZ80.cpu",  "ZilogZ80_Sum.a",            new long[] { },                55)]
    [InlineData("ZilogZ80.cpu",  "ZilogZ80_ArraySum.a",       new long[] { },                100)]
    [InlineData("ZilogZ80.cpu",  "ZilogZ80_ExchangeRotate.a", new long[] { },                53)]
    public void Execute_AllFourCpus_AllTwelveSamplePrograms_ProduceExpectedOutput(
        string cpuFile, string asmFile, long[] inputs, long expectedOutput)
    {
        string xml = File.ReadAllText(Path.Combine("SampleAssignments", cpuFile));
        string source = File.ReadAllText(Path.Combine("SampleAssignments", asmFile));

        var loader = new LegacyCpuXmlLoader();
        var machine = loader.LoadFromXml(xml);

        var specs = machine.Instructions.Select(inst =>
        {
            var instFields = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            var asmFields = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(n => machine.Fields[n])
                .Select(f => new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue)).ToList();
            return new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields);
        }).ToList();

        var assembler = new CpuSim.Assembler.Assembler(specs, cellSizeBits: 8);
        var program = assembler.Assemble(source, machine.GlobalEqus);

        var ram = machine.Rams.Values.First();
        ram.LoadImage(program.Image, 0);

        var io = new StringIOChannel(inputs);
        var memMap = new Dictionary<string, IMemorySubsystem> { [ram.Id] = ram };
        var ctx = new CpuExecutionContext(io, memMap);

        var fetchSeq = machine.FetchMicroRefs.Select(r => machine.Microinstructions[r]).ToList();
        var rtlDefs = machine.Instructions.Select(i =>
        {
            string opName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return new RtlInstructionDef(i.Name, i.Opcode, machine.Fields[opName].NumBits,
                i.MicroRefs.Select(r => machine.Microinstructions[r]).ToList());
        }).ToList();

        var engine = new RtlSequentialEngine(fetchSeq, rtlDefs, machine.ConditionBits.Values, machine.ProgramCounter, ctx);
        engine.RunUntilHalt(maxInstructions: 2000);

        Assert.True(engine.IsHalted, $"{cpuFile} / {asmFile} did not halt cleanly.");
        Assert.Single(io.Outputs);
        Assert.Equal(expectedOutput, io.Outputs[0]);
    }

    [Fact]
    public void CpuDefinitionValidator_ValidatesZilogZ80_WithZeroErrors()
    {
        string xml = File.ReadAllText("SampleAssignments/ZilogZ80.cpu");
        var validator = new CpuDefinitionValidator();
        var res = validator.ValidateXml(xml);

        Assert.True(res.IsValid);
        Assert.Equal(0, res.ErrorCount);
        Assert.Equal(47, res.InstructionCount);
    }

    [Fact]
    public void CachedMemorySubsystem_DirtyEviction_PreservesRamDataWithoutCorruption()
    {
        var ram = new FlatRam("ram", "Main", length: 128, cellSizeBits: 8, accessLatencyCycles: 10);
        var cache = new CachedMemorySubsystem("l1", ram, new CacheConfig(
            Name: "L1 Test",
            TotalSizeBytes: 32,
            BlockSizeBytes: 16,
            Associativity: 1,
            HitLatencyCycles: 1,
            WritePolicy: WritePolicy.WriteBack,
            WriteAllocatePolicy: WriteAllocatePolicy.WriteAllocate,
            ReplacementPolicy: ReplacementPolicyType.Lru
        ));

        // Write 0xAB to address 0x00 (Set 0, Tag 0) -> marks line dirty
        cache.Write(0x00, 8, 0xAB);
        Assert.Equal(0xABUL, ram.Read(0x00, 8).Data);

        // Read address 0x20 (Set 0, Tag 1) -> evicts dirty Set 0, Tag 0 line
        var res = cache.Read(0x20, 8);
        Assert.True(res.CausedWriteBack);
        Assert.Equal(1, cache.Stats.WriteBacks);

        // RAM[0x00] MUST still be 0xAB (must NOT be overwritten with 0!)
        Assert.Equal(0xABUL, ram.Read(0x00, 8).Data);
    }
}
