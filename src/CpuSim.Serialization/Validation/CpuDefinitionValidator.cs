using System.Xml;
using System.Xml.Linq;
using CpuSim.Serialization.LegacyXml;

namespace CpuSim.Serialization.Validation;

public sealed record CpuValidationIssue(
    string Severity,
    string Category,
    string Target,
    string Message
);

public sealed record CpuValidationResult(
    bool IsValid,
    int ErrorCount,
    int WarningCount,
    int RegisterCount,
    int InstructionCount,
    int MicroinstructionCount,
    IReadOnlyList<CpuValidationIssue> Issues
);

public sealed class CpuDefinitionValidator
{
    private static readonly string[] GeneralIdRefAttributes =
    [
        "register", "overflowBit", "carryBit", "source", "dest",
        "source1", "source2", "destination", "index", "ir",
        "buffer", "memory", "data", "address", "microRef",
        "ram", "programCounter"
    ];

    public CpuValidationResult ValidateXml(string xmlContent)
    {
        var issues = new List<CpuValidationIssue>();

        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            issues.Add(new CpuValidationIssue("ERROR", "XML", "Document", "CPU XML content is empty."));
            return BuildResult(issues, 0, 0, 0);
        }

        // Stage 1: XML Well-formedness & Root Check
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore };
            using var sr = new StringReader(xmlContent);
            using var reader = XmlReader.Create(sr, settings);
            doc = XDocument.Load(reader);
        }
        catch (Exception ex)
        {
            issues.Add(new CpuValidationIssue("ERROR", "XML", "Parser", $"XML syntax error: {ex.Message}"));
            return BuildResult(issues, 0, 0, 0);
        }

        var root = doc.Root;
        if (root is null || !root.Name.LocalName.Equals("Machine", StringComparison.Ordinal))
        {
            issues.Add(new CpuValidationIssue("ERROR", "Schema", "Root", "Root element must be <Machine>."));
            return BuildResult(issues, 0, 0, 0);
        }

        // Stage 2: Unique ID & IDREF Referential Integrity
        var declaredIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var el in root.Descendants())
        {
            string? id = (string?)el.Attribute("id");
            if (string.IsNullOrWhiteSpace(id)) continue;

            if (!declaredIds.TryAdd(id, el.Name.LocalName))
            {
                issues.Add(new CpuValidationIssue("ERROR", "ID", id, $"Duplicate id '{id}' on <{el.Name.LocalName}>."));
            }
        }

        foreach (var el in root.Descendants())
        {
            foreach (string attr in GeneralIdRefAttributes)
            {
                string? refVal = (string?)el.Attribute(attr);
                if (!string.IsNullOrWhiteSpace(refVal) && !declaredIds.ContainsKey(refVal))
                {
                    string target = (string?)el.Attribute("name") ?? el.Name.LocalName;
                    issues.Add(new CpuValidationIssue("ERROR", "IDREF", target,
                        $"<{el.Name.LocalName} {attr}=\"{refVal}\"> references an undeclared id."));
                }
            }

            if (el.Name.LocalName == "SetCondBit")
            {
                string? bitRef = (string?)el.Attribute("bit");
                if (string.IsNullOrWhiteSpace(bitRef) || !declaredIds.ContainsKey(bitRef))
                {
                    string target = (string?)el.Attribute("name") ?? "SetCondBit";
                    issues.Add(new CpuValidationIssue("ERROR", "IDREF", target,
                        $"<SetCondBit bit=\"{bitRef}\"> references an undeclared ConditionBit id."));
                }
            }
        }

        // Stage 3: Hardware Constraints Check
        var regElements = root.Elements("Register")
            .Concat(root.Elements("RegisterArray").Elements("Register"))
            .ToList();

        foreach (var reg in regElements)
        {
            string rName = (string?)reg.Attribute("name") ?? "(unnamed)";
            if (!int.TryParse((string?)reg.Attribute("width"), out int w) || w < 1 || w > 64)
            {
                issues.Add(new CpuValidationIssue("ERROR", "Hardware", rName,
                    $"Register '{rName}' width must be between 1 and 64 bits."));
            }
        }

        var ramElements = root.Elements("RAM").ToList();
        if (ramElements.Count == 0)
        {
            issues.Add(new CpuValidationIssue("ERROR", "Hardware", "RAM", "At least one <RAM> module is required."));
        }
        else
        {
            foreach (var ram in ramElements)
            {
                string ramName = (string?)ram.Attribute("name") ?? "RAM";
                int cellSize = (int?)ram.Attribute("cellSize") ?? 8;
                int length = (int?)ram.Attribute("length") ?? 0;
                if (cellSize != 8)
                    issues.Add(new CpuValidationIssue("ERROR", "Hardware", ramName,
                        $"RAM '{ramName}' has cellSize={cellSize}, but CpuSimNext FlatRam currently requires cellSize=8."));
                if (length <= 0)
                    issues.Add(new CpuValidationIssue("ERROR", "Hardware", ramName,
                        $"RAM '{ramName}' length must be greater than 0."));
            }
        }

        string? pcRef = (string?)root.Element("ProgramCounterInfo")?.Attribute("programCounter");
        if (string.IsNullOrWhiteSpace(pcRef))
        {
            issues.Add(new CpuValidationIssue("ERROR", "Hardware", "ProgramCounterInfo",
                "<ProgramCounterInfo programCounter=\"...\"/> is missing."));
        }
        else if (declaredIds.TryGetValue(pcRef, out var pcTag) && pcTag != "Register")
        {
            issues.Add(new CpuValidationIssue("ERROR", "Hardware", "ProgramCounterInfo",
                $"programCounter '{pcRef}' must reference a <Register>, found <{pcTag}>."));
        }

        bool hasHaltBit = root.Elements("ConditionBit").Any(cb => (bool?)cb.Attribute("halt") == true);
        if (!hasHaltBit)
        {
            issues.Add(new CpuValidationIssue("WARN", "Hardware", "ConditionBit",
                "No <ConditionBit halt=\"true\"/> declared. Program may not halt cleanly."));
        }

        // Stage 4: ISA & Bit-Width Verification
        var fields = new Dictionary<string, (int Bits, string Type)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in root.Elements("Field"))
        {
            string fName = (string?)f.Attribute("name") ?? "";
            if (string.IsNullOrWhiteSpace(fName)) continue;
            int bits = (int?)f.Attribute("numBits") ?? 0;
            if (bits <= 0)
                issues.Add(new CpuValidationIssue("ERROR", "ISA", fName, $"Field '{fName}' numBits must be > 0."));
            fields[fName] = (bits, (string?)f.Attribute("type") ?? "required");
        }

        var instElements = root.Elements("MachineInstruction").ToList();
        if (instElements.Count == 0)
        {
            issues.Add(new CpuValidationIssue("WARN", "ISA", "MachineInstruction", "No <MachineInstruction> defined."));
        }

        var seenInstNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenOpcodes = new Dictionary<(int OpBits, ulong Opcode), string>();
        int? expectedWordBits = null;

        foreach (var mi in instElements)
        {
            string miName = (string?)mi.Attribute("name") ?? "(unnamed)";
            if (!seenInstNames.Add(miName))
                issues.Add(new CpuValidationIssue("ERROR", "ISA", miName, $"Duplicate instruction name '{miName}'."));

            string fmtStr = (string?)mi.Attribute("instructionFormat") ?? "";
            string asmStr = (string?)mi.Attribute("assemblyFormat") ?? "";
            var fmtFields = fmtStr.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var asmFields = asmStr.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (fmtFields.Length == 0)
            {
                issues.Add(new CpuValidationIssue("ERROR", "ISA", miName, "instructionFormat is empty."));
                continue;
            }

            int totalBits = 0;
            bool allFieldsExist = true;
            foreach (var fn in fmtFields)
            {
                if (!fields.TryGetValue(fn, out var fInfo))
                {
                    issues.Add(new CpuValidationIssue("ERROR", "ISA", miName, $"Unknown field '{fn}' in instructionFormat."));
                    allFieldsExist = false;
                }
                else
                {
                    totalBits += fInfo.Bits;
                }
            }

            foreach (var afn in asmFields)
            {
                if (!fields.ContainsKey(afn))
                    issues.Add(new CpuValidationIssue("ERROR", "ISA", miName, $"Unknown field '{afn}' in assemblyFormat."));
            }

            if (allFieldsExist)
            {
                expectedWordBits ??= totalBits;
                if (totalBits != expectedWordBits.Value)
                {
                    issues.Add(new CpuValidationIssue("ERROR", "ISA", miName,
                        $"Instruction bit width ({totalBits} bits) does not match expected width ({expectedWordBits.Value} bits)."));
                }
                if (totalBits % 8 != 0)
                {
                    issues.Add(new CpuValidationIssue("WARN", "ISA", miName,
                        $"Instruction width ({totalBits} bits) is not a multiple of 8 bits."));
                }

                // Opcode range & duplicate check
                int opBits = fields[fmtFields[0]].Bits;
                string opStr = (string?)mi.Attribute("opcode") ?? "";
                try
                {
                    ulong opVal = Convert.ToUInt64(opStr, 16);
                    ulong maxOp = opBits >= 64 ? ulong.MaxValue : (1UL << opBits) - 1;
                    if (opVal > maxOp)
                    {
                        issues.Add(new CpuValidationIssue("ERROR", "ISA", miName,
                            $"Opcode 0x{opVal:X} exceeds {opBits}-bit field '{fmtFields[0]}' capacity (max 0x{maxOp:X})."));
                    }
                    else if (seenOpcodes.TryGetValue((opBits, opVal), out var prevInst))
                    {
                        issues.Add(new CpuValidationIssue("ERROR", "ISA", miName,
                            $"Duplicate opcode 0x{opVal:X} (already assigned to '{prevInst}')."));
                    }
                    else
                    {
                        seenOpcodes[(opBits, opVal)] = miName;
                    }
                }
                catch
                {
                    issues.Add(new CpuValidationIssue("ERROR", "ISA", miName, $"Invalid hexadecimal opcode '{opStr}'."));
                }
            }

            // Check End microinstruction
            var miMicros = mi.Elements("Microinstruction").Select(m => (string?)m.Attribute("microRef") ?? "").ToList();
            if (miMicros.Count == 0)
            {
                issues.Add(new CpuValidationIssue("WARN", "Microcode", miName, "Instruction has no microinstructions."));
            }
            else
            {
                string lastRef = miMicros[^1];
                if (!declaredIds.TryGetValue(lastRef, out var lastTag) || lastTag != "End")
                {
                    issues.Add(new CpuValidationIssue("WARN", "Microcode", miName,
                        "Instruction execute sequence does not terminate with an <End> microinstruction."));
                }
            }
        }

        // Stage 5: FetchSequence Verification
        var fetchMicros = root.Element("FetchSequence")?
            .Elements("Microinstruction")
            .Select(m => (string?)m.Attribute("microRef") ?? "")
            .ToList() ?? [];

        if (fetchMicros.Count == 0)
        {
            issues.Add(new CpuValidationIssue("ERROR", "Fetch", "FetchSequence", "<FetchSequence> is missing or empty."));
        }
        else
        {
            bool hasDecode = fetchMicros.Any(r => declaredIds.TryGetValue(r, out var tag) && tag == "Decode");
            if (!hasDecode)
            {
                issues.Add(new CpuValidationIssue("ERROR", "Fetch", "FetchSequence",
                    "<FetchSequence> must contain a <Decode> microinstruction."));
            }
        }

        // Stage 6: Runtime Loader Dry-Run
        int microCount = 0;
        if (issues.All(i => i.Severity != "ERROR"))
        {
            try
            {
                var loader = new LegacyCpuXmlLoader();
                var loaded = loader.LoadFromXml(xmlContent);
                microCount = loaded.Microinstructions.Count;
            }
            catch (Exception ex)
            {
                issues.Add(new CpuValidationIssue("ERROR", "Loader", "DryRun", $"Runtime instantiation failed: {ex.Message}"));
            }
        }

        return BuildResult(issues, regElements.Count, instElements.Count, microCount);
    }

    private static CpuValidationResult BuildResult(List<CpuValidationIssue> issues, int regCount, int instCount, int microCount)
    {
        int errors = issues.Count(i => i.Severity == "ERROR");
        int warnings = issues.Count(i => i.Severity == "WARN");
        return new CpuValidationResult(errors == 0, errors, warnings, regCount, instCount, microCount, issues);
    }

    public static string CreateMinimalTemplateXml(string machineName = "CustomCpu16.cpu") => $$"""
<?xml version="1.0" encoding="UTF-8"?>
<Machine name="{{machineName}}">
	<!--............. Punctuation Options .............-->
	<PunctChar char="_" use="symbol" />
	<PunctChar char="+" use="symbol" />
	<PunctChar char="-" use="symbol" />
	<PunctChar char="," use="token" />
	<PunctChar char="." use="pseudo" />
	<PunctChar char=":" use="label" />
	<PunctChar char=";" use="comment" />

	<!--......... machine instruction fields ............-->
	<Field name="op" type="required" numBits="4" relativity="absolute" signed="false" defaultValue="0" id="field_op" />
	<Field name="addr" type="required" numBits="12" relativity="absolute" signed="false" defaultValue="0" id="field_addr" />
	<Field name="unused12" type="ignored" numBits="12" relativity="absolute" signed="false" defaultValue="0" id="field_unused12" />

	<!--............. registers .....................-->
	<Register name="pc" width="12" initialValue="0" readOnly="false" id="reg_pc" />
	<Register name="acc" width="16" initialValue="0" readOnly="false" id="reg_acc" />
	<Register name="ir" width="16" initialValue="0" readOnly="false" id="reg_ir" />
	<Register name="mar" width="12" initialValue="0" readOnly="false" id="reg_mar" />
	<Register name="mdr" width="16" initialValue="0" readOnly="false" id="reg_mdr" />
	<Register name="status" width="4" initialValue="0" readOnly="false" id="reg_status" />

	<!--............. condition bits ................-->
	<ConditionBit name="halt-bit" bit="0" register="reg_status" halt="true" id="cb_halt" />

	<!--............. rams ..........................-->
	<RAM name="Main" length="128" cellSize="8" id="ram_main" />

	<!--............. microinstructions .............-->
	<Increment name="inc2-pc" register="reg_pc" delta="2" id="mi_inc_pc" />
	<Arithmetic name="acc+mdr-&gt;acc" type="ADD" source1="reg_acc" source2="reg_mdr" destination="reg_acc" id="mi_add" />
	<TransferRtoR name="pc-&gt;mar" source="reg_pc" srcStartBit="0" dest="reg_mar" destStartBit="0" numBits="12" id="mi_pc2mar" />
	<TransferRtoR name="mdr-&gt;ir" source="reg_mdr" srcStartBit="0" dest="reg_ir" destStartBit="0" numBits="16" id="mi_mdr2ir" />
	<TransferRtoR name="ir(4-15)-&gt;mar" source="reg_ir" srcStartBit="4" dest="reg_mar" destStartBit="0" numBits="12" id="mi_ir2mar" />
	<TransferRtoR name="mdr-&gt;acc" source="reg_mdr" srcStartBit="0" dest="reg_acc" destStartBit="0" numBits="16" id="mi_mdr2acc" />
	<TransferRtoR name="acc-&gt;mdr" source="reg_acc" srcStartBit="0" dest="reg_mdr" destStartBit="0" numBits="16" id="mi_acc2mdr" />
	<Decode name="decode-ir" ir="reg_ir" id="mi_decode" />
	<SetCondBit name="set-halt" bit="cb_halt" value="1" id="mi_halt" />
	<IO name="output-acc" direction="output" type="integer" buffer="reg_acc" connection="[Console]" id="mi_out" />
	<MemoryAccess name="Main[mar]-&gt;mdr" direction="read" memory="ram_main" data="reg_mdr" address="reg_mar" id="mi_read" />
	<MemoryAccess name="mdr-&gt;Main[mar]" direction="write" memory="ram_main" data="reg_mdr" address="reg_mar" id="mi_write" />
	<End id="mi_end" />

	<!--............. fetch sequence ................-->
	<FetchSequence>
		<Microinstruction microRef="mi_pc2mar" />
		<Microinstruction microRef="mi_read" />
		<Microinstruction microRef="mi_mdr2ir" />
		<Microinstruction microRef="mi_inc_pc" />
		<Microinstruction microRef="mi_decode" />
	</FetchSequence>

	<!--............. machine instructions ..........-->
	<MachineInstruction name="halt" opcode="0" instructionFormat="op unused12" assemblyFormat="op" instructionColors="#9ce5f7 #cbd5e1" assemblyColors="#9ce5f7">
		<Microinstruction microRef="mi_halt" />
		<Microinstruction microRef="mi_end" />
	</MachineInstruction>
	<MachineInstruction name="load" opcode="1" instructionFormat="op addr" assemblyFormat="op addr" instructionColors="#acd0a5 #b68699" assemblyColors="#acd0a5 #b68699">
		<Microinstruction microRef="mi_ir2mar" />
		<Microinstruction microRef="mi_read" />
		<Microinstruction microRef="mi_mdr2acc" />
		<Microinstruction microRef="mi_end" />
	</MachineInstruction>
	<MachineInstruction name="store" opcode="2" instructionFormat="op addr" assemblyFormat="op addr" instructionColors="#e2c8c7 #d0ddda" assemblyColors="#e2c8c7 #d0ddda">
		<Microinstruction microRef="mi_ir2mar" />
		<Microinstruction microRef="mi_acc2mdr" />
		<Microinstruction microRef="mi_write" />
		<Microinstruction microRef="mi_end" />
	</MachineInstruction>
	<MachineInstruction name="add" opcode="3" instructionFormat="op addr" assemblyFormat="op addr" instructionColors="#d484c0 #a394f8" assemblyColors="#d484c0 #a394f8">
		<Microinstruction microRef="mi_ir2mar" />
		<Microinstruction microRef="mi_read" />
		<Microinstruction microRef="mi_add" />
		<Microinstruction microRef="mi_end" />
	</MachineInstruction>
	<MachineInstruction name="out" opcode="4" instructionFormat="op unused12" assemblyFormat="op" instructionColors="#dfcec3 #cbd5e1" assemblyColors="#dfcec3">
		<Microinstruction microRef="mi_out" />
		<Microinstruction microRef="mi_end" />
	</MachineInstruction>

	<!--............. metadata ......................-->
	<LoadingInfo ram="ram_main" startingAddress="0" />
	<IndexingInfo indexFromRight="false" />
	<ProgramCounterInfo programCounter="reg_pc" />
</Machine>
""";
}
