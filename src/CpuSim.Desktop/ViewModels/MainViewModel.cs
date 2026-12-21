using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CpuSim.Assembler;
using CpuSim.Core.Execution;
using CpuSim.Core.Hardware;
using CpuSim.Serialization.LegacyXml;
using CpuSim.Serialization.Validation;
using Microsoft.Win32;

namespace CpuSim.Desktop.ViewModels;

public sealed record RegisterRow(string Changed, string Name, int Width, string HexValue, long SignedValue, string BinaryValue);
public sealed record ConditionBitRow(string Name, string RegisterName, int BitIndex, bool IsHalt, bool Value);
public sealed record RamRow(string AddressHex, int AddressDec, string ByteHex, string Word16Hex, short Word16Dec, string SourceLine);
public sealed record SymbolRow(string Name, int AddressDec, string AddressHex);
public sealed record InstructionRow(string Name, string OpcodeHex, string InstructionFormat, string AssemblyFormat, int MicroCount);
public sealed record InstructionFieldBitRow(string FieldName, string FieldType, string BitRange, int NumBits, string BitPattern, string ColorHex);
public sealed record PipelineStageRow(string Stage, string Status, string PcHex, string Instruction, string RawHex);
public sealed record CpuValidationIssueRow(string Severity, string Category, string Target, string Message);

public sealed class MainViewModel : INotifyPropertyChanged
{
    private LoadedMachineDto? _machine;
    private FlatRam? _mainRam;
    private CachedMemorySubsystem? _l1Cache;
    private PipelinedEngine? _pipeline;
    private RtlSequentialEngine? _rtlEngine;
    private AssembledProgram? _assembled;
    private Dictionary<string, ulong> _prevRegisterValues = new();

    private string _machineTitle = "No machine loaded";
    private string _assemblySource = "";
    private string? _currentAssemblyPath;
    private bool _isAssemblyModified;
    private bool _suppressModifiedTracking;
    private string _statusMessage = "Ready. Load a .cpu machine and .a assembly file.";
    private string _logOutput = "";
    private string _pipelineSummary = "Instructions: 0 | Cycles: 0 | Stalls: 0 | Flushes: 0";
    private string _cacheSummary = "L1 Cache (32B, 16B block, Direct-Mapped, Write-Back) - Accesses: 0 | Miss Rate: 0.0%";
    private InstructionRow? _selectedInstruction;
    private string _selectedInstructionSummary = "Select an instruction above to inspect its bit pattern.";
    private string _ioInputText = "10, 20, 30, -1";
    private readonly Queue<long> _ioInputQueue = new();
    private readonly Queue<(ulong Pc, ulong Raw, string Name)> _pipeQueue = new();
    private string? _currentMachinePath;
    private string _currentMachineXml = "";
    private string _cpuDesignerXml = "";
    private string _validationSummary = "Not validated yet. Click 'Validate CPU' to inspect XML, IDREFs, bit-widths, and microcode.";
    private string _newRegName = "temp";
    private string _newRegWidth = "16";
    private string _newFieldName = "imm8";
    private string _newFieldBits = "8";

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<RegisterRow> Registers { get; } = [];
    public ObservableCollection<ConditionBitRow> ConditionBits { get; } = [];
    public ObservableCollection<RamRow> RamCells { get; } = [];
    public ObservableCollection<SymbolRow> Symbols { get; } = [];
    public ObservableCollection<InstructionRow> Instructions { get; } = [];
    public ObservableCollection<InstructionFieldBitRow> SelectedInstructionFields { get; } = [];
    public ObservableCollection<PipelineStageRow> PipelineStages { get; } = [];
    public ObservableCollection<CpuValidationIssueRow> ValidationIssues { get; } = [];

    public string MachineTitle { get => _machineTitle; set => SetField(ref _machineTitle, value); }
    public string AssemblySource
    {
        get => _assemblySource;
        set
        {
            if (SetField(ref _assemblySource, value) && !_suppressModifiedTracking)
            {
                _isAssemblyModified = true;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AssemblyEditorHeader)));
            }
        }
    }

    public string AssemblyEditorHeader
    {
        get
        {
            string fileName = string.IsNullOrWhiteSpace(_currentAssemblyPath)
                ? "Untitled.a"
                : Path.GetFileName(_currentAssemblyPath);
            return _isAssemblyModified
                ? $"Assembly Editor — {fileName}*"
                : $"Assembly Editor — {fileName}";
        }
    }
    public string StatusMessage { get => _statusMessage; set => SetField(ref _statusMessage, value); }
    public string LogOutput { get => _logOutput; set => SetField(ref _logOutput, value); }
    public string PipelineSummary { get => _pipelineSummary; set => SetField(ref _pipelineSummary, value); }
    public string CacheSummary { get => _cacheSummary; set => SetField(ref _cacheSummary, value); }
    public string SelectedInstructionSummary { get => _selectedInstructionSummary; set => SetField(ref _selectedInstructionSummary, value); }
    public string IoInputText { get => _ioInputText; set => SetField(ref _ioInputText, value); }
    public string CpuDesignerXml { get => _cpuDesignerXml; set => SetField(ref _cpuDesignerXml, value); }
    public string ValidationSummary { get => _validationSummary; set => SetField(ref _validationSummary, value); }
    public string NewRegName { get => _newRegName; set => SetField(ref _newRegName, value); }
    public string NewRegWidth { get => _newRegWidth; set => SetField(ref _newRegWidth, value); }
    public string NewFieldName { get => _newFieldName; set => SetField(ref _newFieldName, value); }
    public string NewFieldBits { get => _newFieldBits; set => SetField(ref _newFieldBits, value); }

    public InstructionRow? SelectedInstruction
    {
        get => _selectedInstruction;
        set
        {
            if (SetField(ref _selectedInstruction, value))
                UpdateSelectedInstructionBits();
        }
    }

    public ICommand OpenMachineCommand { get; }
    public ICommand OpenAssemblyCommand { get; }
    public ICommand NewAssemblyCommand { get; }
    public ICommand SaveAssemblyCommand { get; }
    public ICommand SaveAssemblyAsCommand { get; }
    public ICommand AssembleCommand { get; }
    public ICommand StepPipelineCommand { get; }
    public ICommand Run10CyclesCommand { get; }
    public ICommand RunToHaltCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand NewCpuTemplateCommand { get; }
    public ICommand LoadCurrentCpuToDesignerCommand { get; }
    public ICommand ValidateCpuDesignCommand { get; }
    public ICommand ApplyCpuDesignCommand { get; }
    public ICommand SaveCpuDesignCommand { get; }
    public ICommand QuickAddRegisterCommand { get; }
    public ICommand QuickAddFieldCommand { get; }

    public MainViewModel()
    {
        OpenMachineCommand = new RelayCommand(OpenMachineDialog);
        OpenAssemblyCommand = new RelayCommand(OpenAssemblyDialog);
        NewAssemblyCommand = new RelayCommand(NewAssembly);
        SaveAssemblyCommand = new RelayCommand(SaveAssembly);
        SaveAssemblyAsCommand = new RelayCommand(SaveAssemblyAsDialog);
        AssembleCommand = new RelayCommand(AssembleAndLoad);
        StepPipelineCommand = new RelayCommand(() => StepInstructions(1));
        Run10CyclesCommand = new RelayCommand(() => StepInstructions(10));
        RunToHaltCommand = new RelayCommand(RunToHalt);
        ResetCommand = new RelayCommand(() => ResetSimulation(clearLog: true));
        NewCpuTemplateCommand = new RelayCommand(LoadMinimalCpuTemplate);
        LoadCurrentCpuToDesignerCommand = new RelayCommand(LoadCurrentCpuToDesigner);
        ValidateCpuDesignCommand = new RelayCommand(() => ValidateCpuDesign());
        ApplyCpuDesignCommand = new RelayCommand(ApplyCpuDesign);
        SaveCpuDesignCommand = new RelayCommand(SaveCpuDesignAsDialog);
        QuickAddRegisterCommand = new RelayCommand(QuickAddRegisterToDesigner);
        QuickAddFieldCommand = new RelayCommand(QuickAddFieldToDesigner);

        TryLoadDefaultSamples();
    }

    private void TryLoadDefaultSamples()
    {
        string baseDir = AppContext.BaseDirectory;
        string cpuPath = Path.Combine(baseDir, "SampleAssignments", "Risc16.cpu");
        string asmPath = Path.Combine(baseDir, "SampleAssignments", "Risc16_Sum.a");

        if (!File.Exists(cpuPath))
        {
            cpuPath = Path.Combine(baseDir, "SampleAssignments", "Wombat1.cpu");
            asmPath = Path.Combine(baseDir, "SampleAssignments", "W1-0.a");
        }

        if (File.Exists(cpuPath))
            LoadMachineFromFile(cpuPath);

        if (File.Exists(asmPath))
        {
            LoadAssemblyText(File.ReadAllText(asmPath), asmPath);
            AppendLog($"Loaded sample assembly: {Path.GetFileName(asmPath)}");
        }

        if (_machine is not null && !string.IsNullOrWhiteSpace(AssemblySource))
            AssembleAndLoad();
    }

    private void OpenMachineDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open CPUSim Machine (.cpu)",
            Filter = "CPUSim Machine (*.cpu)|*.cpu|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            LoadMachineFromFile(dlg.FileName);
    }

    private void LoadAssemblyText(string content, string? filePath)
    {
        _suppressModifiedTracking = true;
        try
        {
            AssemblySource = content;
            _currentAssemblyPath = filePath;
            _isAssemblyModified = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AssemblyEditorHeader)));
        }
        finally
        {
            _suppressModifiedTracking = false;
        }
    }

    private void NewAssembly()
    {
        LoadAssemblyText("", null);
        StatusMessage = "New assembly buffer created (Untitled.a).";
        AppendLog("Created new empty assembly file.");
    }

    private void OpenAssemblyDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open Assembly Source (.a, .asm)",
            Filter = "Assembly Files (*.a;*.asm;*.txt)|*.a;*.asm;*.txt|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                LoadAssemblyText(File.ReadAllText(dlg.FileName), dlg.FileName);
                StatusMessage = $"Loaded assembly: {Path.GetFileName(dlg.FileName)}";
                AppendLog($"Loaded assembly file: {dlg.FileName}");
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to open assembly: {ex.Message}";
                AppendLog($"[FILE ERROR] {ex.Message}");
            }
        }
    }

    private void SaveAssembly()
    {
        if (string.IsNullOrWhiteSpace(_currentAssemblyPath))
        {
            SaveAssemblyAsDialog();
            return;
        }

        WriteAssemblyToFile(_currentAssemblyPath);
    }

    private void SaveAssemblyAsDialog()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save Assembly Source (.a)",
            Filter = "Assembly Files (*.a)|*.a|ASM Files (*.asm)|*.asm|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            DefaultExt = ".a",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(_currentAssemblyPath)
                ? "program.a"
                : Path.GetFileName(_currentAssemblyPath)
        };

        if (!string.IsNullOrWhiteSpace(_currentAssemblyPath))
        {
            string? dir = Path.GetDirectoryName(_currentAssemblyPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                dlg.InitialDirectory = dir;
        }

        if (dlg.ShowDialog() == true)
            WriteAssemblyToFile(dlg.FileName);
    }

    private void WriteAssemblyToFile(string filePath)
    {
        try
        {
            File.WriteAllText(filePath, AssemblySource ?? "", System.Text.Encoding.UTF8);
            _currentAssemblyPath = filePath;
            _isAssemblyModified = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AssemblyEditorHeader)));
            StatusMessage = $"Saved assembly: {Path.GetFileName(filePath)}";
            AppendLog($"Saved assembly file: {filePath}");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to save assembly: {ex.Message}";
            AppendLog($"[SAVE ERROR] {ex.Message}");
        }
    }

    private void LoadMachineFromFile(string path)
    {
        try
        {
            string xmlContent = File.ReadAllText(path);
            var loader = new LegacyCpuXmlLoader();
            var loaded = loader.LoadFromXml(xmlContent);
            _currentMachinePath = path;
            _currentMachineXml = xmlContent;
            CpuDesignerXml = xmlContent;
            ActivateMachine(loaded, Path.GetFileName(path));
            ValidateCpuDesign(silentLog: true);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load machine: {ex.Message}";
            AppendLog($"[ERROR] {ex.Message}");
        }
    }

    private void ActivateMachine(LoadedMachineDto loaded, string sourceLabel)
    {
        _machine = loaded;
        MachineTitle = $"{_machine.Name} (Registers: {_machine.Registers.Count}, ISA: {_machine.Instructions.Count})";

        var firstRam = _machine.Rams.Values.FirstOrDefault();
        _mainRam = new FlatRam(
            firstRam?.Id ?? "ram0",
            firstRam?.Name ?? "Main",
            firstRam?.AddressableCells ?? 256,
            firstRam?.CellSizeBits ?? 8,
            accessLatencyCycles: 10
        );

        _l1Cache = new CachedMemorySubsystem("l1", _mainRam, new CacheConfig(
            Name: "L1 Unified",
            TotalSizeBytes: 32,
            BlockSizeBytes: 16,
            Associativity: 1,
            HitLatencyCycles: 1,
            WritePolicy: WritePolicy.WriteBack,
            WriteAllocatePolicy: WriteAllocatePolicy.WriteAllocate,
            ReplacementPolicy: ReplacementPolicyType.Lru
        ));

        BuildEngines();

        Instructions.Clear();
        foreach (var inst in _machine.Instructions)
        {
            Instructions.Add(new InstructionRow(
                inst.Name,
                $"0x{inst.Opcode:X}",
                inst.InstructionFormat,
                inst.AssemblyFormat,
                inst.MicroRefs.Count
            ));
        }

        SelectedInstruction = Instructions.FirstOrDefault();
        SnapshotRegisters();
        RefreshHardwareViews();
        StatusMessage = $"Loaded machine: {_machine.Name}";
        AppendLog($"Loaded machine '{_machine.Name}' from {sourceLabel}");
    }

    private void LoadMinimalCpuTemplate()
    {
        CpuDesignerXml = CpuDefinitionValidator.CreateMinimalTemplateXml("CustomCpu16.cpu");
        ValidateCpuDesign();
        StatusMessage = "Loaded minimal 16-bit CPU template into CPU Designer.";
        AppendLog("[DESIGNER] Loaded minimal 16-bit CPU template.");
    }

    private void LoadCurrentCpuToDesigner()
    {
        if (string.IsNullOrWhiteSpace(_currentMachineXml))
        {
            StatusMessage = "No active machine XML available.";
            return;
        }
        CpuDesignerXml = _currentMachineXml;
        ValidateCpuDesign();
        StatusMessage = "Loaded current machine XML into CPU Designer.";
    }

    private CpuValidationResult ValidateCpuDesign(bool silentLog = false)
    {
        var validator = new CpuDefinitionValidator();
        var result = validator.ValidateXml(CpuDesignerXml);

        ValidationIssues.Clear();
        if (result.Issues.Count == 0)
        {
            ValidationIssues.Add(new CpuValidationIssueRow(
                "PASS", "All", "Machine",
                "All checks passed (XML, IDREFs, Hardware, ISA bit-widths, FetchSequence, Runtime Loader)."));
        }
        else
        {
            foreach (var issue in result.Issues)
                ValidationIssues.Add(new CpuValidationIssueRow(issue.Severity, issue.Category, issue.Target, issue.Message));
        }

        string statusTag = result.IsValid ? "VALID (PASS)" : "INVALID (FAIL)";
        ValidationSummary = $"{statusTag}  |  Errors: {result.ErrorCount}  |  Warnings: {result.WarningCount}  |  Regs: {result.RegisterCount}, ISA: {result.InstructionCount}, Micros: {result.MicroinstructionCount}";

        if (!silentLog)
        {
            StatusMessage = result.IsValid
                ? $"CPU Validation PASSED ({result.WarningCount} warning(s)). Ready to Apply or Save."
                : $"CPU Validation FAILED with {result.ErrorCount} error(s). See Validation Report.";
            AppendLog($"[VALIDATE] {ValidationSummary}");
        }

        return result;
    }

    private void ApplyCpuDesign()
    {
        var result = ValidateCpuDesign();
        if (!result.IsValid)
        {
            StatusMessage = $"Cannot apply CPU design: {result.ErrorCount} validation error(s) found.";
            return;
        }

        try
        {
            var loader = new LegacyCpuXmlLoader();
            var loaded = loader.LoadFromXml(CpuDesignerXml);
            _currentMachineXml = CpuDesignerXml;
            _assembled = null;
            Symbols.Clear();
            ActivateMachine(loaded, "CPU Designer");
            StatusMessage = $"Applied designed CPU '{loaded.Name}' to simulator. Re-assemble your code to run.";
            AppendLog($"[DESIGNER] Applied '{loaded.Name}' to live simulator.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Apply failed: {ex.Message}";
            AppendLog($"[DESIGNER ERROR] {ex.Message}");
        }
    }

    private void SaveCpuDesignAsDialog()
    {
        var result = ValidateCpuDesign();
        var dlg = new SaveFileDialog
        {
            Title = "Save CPU Machine Definition (.cpu)",
            Filter = "CPUSim Machine (*.cpu)|*.cpu|XML Files (*.xml)|*.xml|All Files (*.*)|*.*",
            DefaultExt = ".cpu",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(_currentMachinePath)
                ? "CustomCpu16.cpu"
                : Path.GetFileName(_currentMachinePath)
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                File.WriteAllText(dlg.FileName, CpuDesignerXml ?? "", System.Text.Encoding.UTF8);
                _currentMachinePath = dlg.FileName;
                StatusMessage = result.IsValid
                    ? $"Saved valid CPU definition: {Path.GetFileName(dlg.FileName)}"
                    : $"Saved CPU definition with {result.ErrorCount} validation error(s): {Path.GetFileName(dlg.FileName)}";
                AppendLog($"[DESIGNER] Saved .cpu file: {dlg.FileName}");
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to save .cpu file: {ex.Message}";
                AppendLog($"[SAVE ERROR] {ex.Message}");
            }
        }
    }

    private void QuickAddRegisterToDesigner()
    {
        string name = (NewRegName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name) || !int.TryParse(NewRegWidth, out int width) || width < 1 || width > 64)
        {
            StatusMessage = "Invalid Register specification (name required, width 1..64).";
            return;
        }

        string safeId = $"reg_{new string(name.Where(char.IsLetterOrDigit).ToArray())}_{Guid.NewGuid().ToString("N")[..4]}";
        string tag = $"\t<Register name=\"{name}\" width=\"{width}\" initialValue=\"0\" readOnly=\"false\" id=\"{safeId}\" />";
        InsertXmlLineIntoDesigner(tag, "<!--............. condition bits", "</Machine>");
        ValidateCpuDesign();
        StatusMessage = $"Added Register '{name}' ({width}-bit) to CPU Designer.";
    }

    private void QuickAddFieldToDesigner()
    {
        string name = (NewFieldName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name) || !int.TryParse(NewFieldBits, out int bits) || bits < 1 || bits > 64)
        {
            StatusMessage = "Invalid Field specification (name required, bits 1..64).";
            return;
        }

        string safeId = $"field_{new string(name.Where(char.IsLetterOrDigit).ToArray())}_{Guid.NewGuid().ToString("N")[..4]}";
        string tag = $"\t<Field name=\"{name}\" type=\"required\" numBits=\"{bits}\" relativity=\"absolute\" signed=\"false\" defaultValue=\"0\" id=\"{safeId}\" />";
        InsertXmlLineIntoDesigner(tag, "<!--............. registers", "</Machine>");
        ValidateCpuDesign();
        StatusMessage = $"Added Field '{name}' ({bits}-bit) to CPU Designer.";
    }

    private void InsertXmlLineIntoDesigner(string xmlLine, string primaryAnchor, string fallbackAnchor)
    {
        if (string.IsNullOrWhiteSpace(CpuDesignerXml))
            CpuDesignerXml = CpuDefinitionValidator.CreateMinimalTemplateXml();

        int idx = CpuDesignerXml.IndexOf(primaryAnchor, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            idx = CpuDesignerXml.IndexOf(fallbackAnchor, StringComparison.OrdinalIgnoreCase);

        if (idx >= 0)
            CpuDesignerXml = CpuDesignerXml.Insert(idx, xmlLine + Environment.NewLine + "\t");
        else
            CpuDesignerXml += Environment.NewLine + xmlLine;
    }

    private void BuildEngines()
    {
        if (_machine is null || _mainRam is null || _l1Cache is null) return;

        var memMap = new Dictionary<string, IMemorySubsystem>();
        foreach (var ram in _machine.Rams.Values)
            memMap[ram.Id] = _l1Cache;

        ResetIoInputQueue();
        _pipeQueue.Clear();

        var io = new CallbackIOChannel(
            onRead: () =>
            {
                if (_ioInputQueue.Count > 0)
                {
                    long val = _ioInputQueue.Dequeue();
                    AppendLog($"[IO IN] {val} (remaining: {_ioInputQueue.Count})");
                    return val;
                }
                AppendLog("[IO IN] 0 (input queue empty)");
                return 0;
            },
            onWrite: val => AppendLog($"[IO OUT] {val} (0x{val:X4})")
        );

        var ctx = new CpuExecutionContext(io, memMap);
        var fetchSeq = _machine.FetchMicroRefs.Select(r => _machine.Microinstructions[r]).ToList();
        var rtlDefs = _machine.Instructions.Select(i =>
        {
            string opFieldName = i.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            int opBits = _machine.Fields[opFieldName].NumBits;
            var execSeq = i.MicroRefs.Select(r => _machine.Microinstructions[r]).ToList();
            return new RtlInstructionDef(i.Name, i.Opcode, opBits, execSeq);
        }).ToList();

        _rtlEngine = new RtlSequentialEngine(fetchSeq, rtlDefs, _machine.ConditionBits.Values, _machine.ProgramCounter, ctx);

        // Separate shadow PC & 1-cycle RAM view for pipeline visualization so every Step advances latches
        var pipePc = new Register("pipe_pc", "pipe_pc", _machine.ProgramCounter?.Width ?? 12, 0);
        var pipeMem = new FlatRam("pipe_ram", "PipeRAM", _mainRam.AddressableCells, _mainRam.CellSizeBits, accessLatencyCycles: 1);
        if (_assembled is not null)
            pipeMem.LoadImage(_assembled.Image, 0);
        _pipeline = new PipelinedEngine(pipeMem, pipeMem, pipePc, instructionStepBytes: 2);
    }

    private void AssembleAndLoad()
    {
        if (_machine is null || _mainRam is null)
        {
            StatusMessage = "Load a .cpu machine first.";
            return;
        }

        try
        {
            var specs = BuildInstructionSpecs(_machine);
            var assembler = new CpuSim.Assembler.Assembler(specs, _mainRam.CellSizeBits);
            _assembled = assembler.Assemble(AssemblySource, _machine.GlobalEqus);

            ResetSimulation(clearLog: false);
            _mainRam.LoadImage(_assembled.Image, 0);

            Symbols.Clear();
            foreach (var kv in _assembled.Symbols.OrderBy(k => k.Value))
                Symbols.Add(new SymbolRow(kv.Key, kv.Value, $"0x{kv.Value:X4}"));

            SnapshotRegisters();
            RefreshHardwareViews();
            StatusMessage = $"Assembled {_assembled.Image.Length} bytes ({_assembled.Symbols.Count} symbols) into RAM.";
            AppendLog($"Assemble OK: {_assembled.Image.Length} bytes loaded at 0x0000.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Assembly error: {ex.Message}";
            AppendLog($"[ASM ERROR] {ex.Message}");
        }
    }

    private void TickPipelineFromQueue()
    {
        if (_pipeline is null) return;

        if (_pipeQueue.Count > 0)
        {
            var next = _pipeQueue.Peek();
            bool consumed = _pipeline.TickTrace(next.Pc, next.Raw, next.Name, BuildPipelineMeta(next.Name), stopFetching: false);
            if (consumed)
                _pipeQueue.Dequeue();
        }
        else if (_pipeline.HasActiveTokens)
        {
            _pipeline.TickTrace(0, 0, "nop", BuildPipelineMeta(""), stopFetching: true);
        }
    }

    private void StepInstructions(int count)
    {
        if (_machine is null || _rtlEngine is null || _pipeline is null)
        {
            StatusMessage = "Load a machine and assemble code first.";
            return;
        }

        if (_rtlEngine.IsHalted && _pipeQueue.Count == 0 && !_pipeline.HasActiveTokens)
        {
            StatusMessage = "CPU is HALTED and pipeline is fully drained. Click Reset to run again.";
            return;
        }

        try
        {
        SnapshotRegisters();

        int executed = 0;
        int drained = 0;
        RtlStepResult? last = null;
        for (int i = 0; i < count; i++)
        {
            if (!_rtlEngine.IsHalted)
            {
                last = _rtlEngine.StepInstruction();
                executed++;
                _pipeQueue.Enqueue((last.PcBefore, last.RawInstruction, last.InstructionName ?? "nop"));
                TickPipelineFromQueue();

                if (last.Halted)
                    AppendLog($"[HALT] Reached '{last.InstructionName}' at PC=0x{last.PcBefore:X4}. Draining remaining pipeline stages...");
            }
            else if (_pipeQueue.Count > 0 || _pipeline.HasActiveTokens)
            {
                TickPipelineFromQueue();
                drained++;
                if (_pipeQueue.Count == 0 && !_pipeline.HasActiveTokens)
                {
                    AppendLog($"[DRAIN] Pipeline completely drained at cycle {_pipeline.CycleCount}.");
                    break;
                }
            }
            else
            {
                break;
            }
        }

        RefreshHardwareViews();
        if (_rtlEngine.IsHalted && _pipeQueue.Count == 0 && !_pipeline.HasActiveTokens)
            StatusMessage = $"HALTED & Pipeline drained (Total instrs: {_rtlEngine.InstructionsExecuted}, Cycles: {_pipeline.CycleCount}).";
        else if (_rtlEngine.IsHalted)
            StatusMessage = $"HALTED — draining pipeline ({drained} drain cycle(s) executed; click Step to finish draining).";
        else
            StatusMessage = $"Executed {executed} instruction(s). Last: {last?.InstructionName} @ 0x{last?.PcBefore:X4}";
        }
        catch (Exception ex)
        {
            RefreshHardwareViews();
            StatusMessage = $"Runtime error: {ex.Message}";
            AppendLog($"[RUNTIME ERROR] {ex.Message}");
        }
    }

    private void RunToHalt()
    {
        if (_machine is null || _rtlEngine is null || _pipeline is null)
        {
            StatusMessage = "Load a machine and assemble code first.";
            return;
        }

        try
        {
        SnapshotRegisters();
        int count = 0;
        while (!_rtlEngine.IsHalted && count < 5000)
        {
            var res = _rtlEngine.StepInstruction();
            if (!res.Executed) break;
            count++;
            _pipeQueue.Enqueue((res.PcBefore, res.RawInstruction, res.InstructionName ?? "nop"));
            TickPipelineFromQueue();
        }

        int maxDrain = Math.Max(50, _pipeQueue.Count * 2 + 10);
        int drained = 0;
        while ((_pipeQueue.Count > 0 || _pipeline.HasActiveTokens) && drained < maxDrain)
        {
            TickPipelineFromQueue();
            drained++;
        }

        RefreshHardwareViews();

        StatusMessage = _rtlEngine.IsHalted
            ? $"Program HALTED & pipeline drained (+{drained} drain cycles). Total instrs: {_rtlEngine.InstructionsExecuted}."
            : $"Stopped at 5000-instruction safety limit.";
        AppendLog(StatusMessage);
        }
        catch (Exception ex)
        {
            RefreshHardwareViews();
            StatusMessage = $"Runtime error: {ex.Message}";
            AppendLog($"[RUNTIME ERROR] {ex.Message}");
        }
    }

    private void ResetSimulation(bool clearLog = true)
    {
        if (clearLog)
            LogOutput = "";

        if (_machine is null || _mainRam is null || _l1Cache is null) return;

        foreach (var reg in _machine.Registers.Values) reg.Reset();
        foreach (var arr in _machine.RegisterArrays.Values) arr.Reset();
        foreach (var cb in _machine.ConditionBits.Values) cb.Reset();
        _l1Cache.Reset();

        if (_assembled is not null)
            _mainRam.LoadImage(_assembled.Image, 0);

        BuildEngines();
        SnapshotRegisters();
        RefreshHardwareViews();
        StatusMessage = "Simulation state reset.";
    }

    private void ResetIoInputQueue()
    {
        _ioInputQueue.Clear();
        if (string.IsNullOrWhiteSpace(_ioInputText)) return;
        var parts = _ioInputText.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (long.TryParse(part.Trim(), out long v))
                _ioInputQueue.Enqueue(v);
        }
    }

    private void SnapshotRegisters()
    {
        _prevRegisterValues.Clear();
        if (_machine is null) return;
        foreach (var r in _machine.Registers.Values)
            _prevRegisterValues[r.Id] = r.RawValue;
    }

    private void RefreshHardwareViews()
    {
        if (_machine is null || _mainRam is null) return;

        Registers.Clear();
        foreach (var r in _machine.Registers.Values)
        {
            bool changed = _prevRegisterValues.TryGetValue(r.Id, out ulong prev) && prev != r.RawValue;
            string bin = Convert.ToString(unchecked((long)r.RawValue), 2).PadLeft(r.Width, '0');
            if (bin.Length > r.Width) bin = bin[^r.Width..];
            Registers.Add(new RegisterRow(changed ? "*" : "", r.Name, r.Width, $"0x{r.RawValue:X}", r.SignedValue, bin));
        }

        ConditionBits.Clear();
        foreach (var cb in _machine.ConditionBits.Values)
            ConditionBits.Add(new ConditionBitRow(cb.Name, cb.Target.Name, cb.BitIndex, cb.IsHaltBit, cb.Value));

        RamCells.Clear();
        int maxDisplay = Math.Min(_mainRam.AddressableCells, 256);
        for (int addr = 0; addr < maxDisplay; addr += 2)
        {
            ulong b0 = _mainRam.Read((ulong)addr, 8).Data;
            ulong word = addr + 1 < maxDisplay ? _mainRam.Read((ulong)addr, 16).Data : (b0 << 8);
            string lineInfo = _assembled is not null && _assembled.AddressToSourceLine.TryGetValue(addr, out int ln)
                ? $"Line {ln}"
                : "";
            RamCells.Add(new RamRow($"0x{addr:X4}", addr, $"0x{b0:X2}", $"0x{word:X4}", unchecked((short)word), lineInfo));
        }

        PipelineStages.Clear();
        if (_pipeline is not null && _rtlEngine is not null)
        {
            AddStage("1. IF  (Fetch)", _pipeline.StageIf);
            AddStage("2. ID  (Decode)", _pipeline.StageId);
            AddStage("3. EX  (Execute)", _pipeline.StageEx);
            AddStage("4. MEM (Memory)", _pipeline.StageMem);
            AddStage("5. WB  (Write-Back)", _pipeline.StageWb);

            PipelineSummary = $"Executed: {_rtlEngine.InstructionsExecuted}  |  Pipe Cycles: {_pipeline.CycleCount}  |  Stalls: {_pipeline.StallCycles}  |  Flushes: {_pipeline.FlushCount}";
        }

        if (_l1Cache is not null)
        {
            var s = _l1Cache.Stats;
            CacheSummary = $"L1 Cache (32B, 16B blk, Direct, WB) — Accesses: {s.TotalAccesses} | R-Hit: {s.ReadHits}, R-Miss: {s.ReadMisses}, W-Hit: {s.WriteHits}, W-Miss: {s.WriteMisses}, WB: {s.WriteBacks} | Miss Rate: {s.MissRate:P1}";
        }
    }

    private static readonly IReadOnlySet<string> EmptyRegSet = new HashSet<string>();
    private static readonly IReadOnlySet<string> SharedRegSet = new HashSet<string> { "R1" };

    private static PipelineMetadata BuildPipelineMeta(string name)
    {
        string n = name.ToLowerInvariant();
        bool isLoad = n is "lw" or "load" or "read" or "in" or "in_a"
            or "lda" or "lda_zp" or "ldx_zp" or "ldy_zp" or "ld_a_mem" or "ld_a_hl";
        bool isStore = n is "sw" or "store" or "write" or "out" or "out_a"
            or "sta" or "sta_zp" or "stx_zp" or "sty_zp" or "ld_mem_a" or "ld_hl_a";
        bool isBranch = n is "beq" or "bne" or "j" or "jal" or "jump" or "jmp"
            or "jmpz" or "jmpn" or "jz" or "jnz" or "jp" or "jp_z" or "jp_nz" or "djnz";
        var readRegs = isLoad ? EmptyRegSet : SharedRegSet;
        var writeRegs = isStore ? EmptyRegSet : SharedRegSet;
        return new PipelineMetadata(readRegs, writeRegs, isLoad, isStore, isBranch);
    }

    private void AddStage(string stageName, PipelineToken token)
    {
        if (token.IsBubble)
            PipelineStages.Add(new PipelineStageRow(stageName, "BUBBLE", "-", "nop", "-"));
        else
            PipelineStages.Add(new PipelineStageRow(stageName, "ACTIVE", $"0x{token.Pc:X4}", token.InstructionName ?? "?", $"0x{token.RawInstruction:X4}"));
    }

    private void UpdateSelectedInstructionBits()
    {
        SelectedInstructionFields.Clear();
        if (_machine is null || _selectedInstruction is null)
        {
            SelectedInstructionSummary = "Select an instruction above to inspect its bit pattern.";
            return;
        }

        var inst = _machine.Instructions.FirstOrDefault(i => i.Name.Equals(_selectedInstruction.Name, StringComparison.OrdinalIgnoreCase));
        if (inst is null) return;

        var fieldNames = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var xmlColors = inst.InstructionColors.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] fallbackPalette = ["#DBEAFE", "#DCFCE7", "#FEF3C7", "#FCE7F3", "#E0E7FF", "#F3E8FF", "#E2E8F0"];

        int totalBits = fieldNames.Sum(n => _machine.Fields.TryGetValue(n, out var f) ? f.NumBits : 0);
        int msbCursor = totalBits - 1;
        var fullPatternParts = new List<string>();

        for (int i = 0; i < fieldNames.Length; i++)
        {
            string fName = fieldNames[i];
            if (!_machine.Fields.TryGetValue(fName, out var field)) continue;

            int hi = msbCursor;
            int lo = msbCursor - field.NumBits + 1;
            msbCursor -= field.NumBits;
            string bitRange = field.NumBits == 1 ? $"b{hi}" : $"b{hi}..b{lo}";

            string pattern;
            string fType;
            if (i == 0)
            {
                // Opcode field: show actual binary value
                pattern = Convert.ToString(unchecked((long)inst.Opcode), 2).PadLeft(field.NumBits, '0');
                if (pattern.Length > field.NumBits) pattern = pattern[^field.NumBits..];
                fType = "opcode";
            }
            else if (field.Type.Equals("ignored", StringComparison.OrdinalIgnoreCase))
            {
                // Ignored/constant field: show default binary value
                ulong defVal = unchecked((ulong)field.DefaultValue);
                pattern = Convert.ToString(unchecked((long)defVal), 2).PadLeft(field.NumBits, '0');
                if (pattern.Length > field.NumBits) pattern = pattern[^field.NumBits..];
                fType = "ignored (fixed)";
            }
            else
            {
                char sym = GetFieldSymbolChar(fName);
                pattern = new string(sym, field.NumBits);
                fType = field.IsSigned ? $"{field.Type} (signed)" : $"{field.Type} (unsigned)";
            }

            string color = (i < xmlColors.Length && xmlColors[i].StartsWith('#') && xmlColors[i].Length == 7)
                ? xmlColors[i]
                : fallbackPalette[i % fallbackPalette.Length];

            SelectedInstructionFields.Add(new InstructionFieldBitRow(
                fName, fType, bitRange, field.NumBits, pattern, color));
            fullPatternParts.Add(pattern);
        }

        SelectedInstructionSummary = $"{inst.Name}  (Opcode: 0x{inst.Opcode:X}, {totalBits}-bit)   |   Bit Layout:  {string.Join(" ", fullPatternParts)}";
    }

    private static char GetFieldSymbolChar(string fieldName)
    {
        string lower = fieldName.ToLowerInvariant();
        if (lower.StartsWith("rd")) return 'd';
        if (lower.StartsWith("rs1")) return 's';
        if (lower.StartsWith("rs2")) return 't';
        if (lower.StartsWith("imm")) return 'i';
        if (lower.StartsWith("addr")) return 'a';
        return lower.Length > 0 ? lower[0] : 'x';
    }

    private static List<InstructionSpec> BuildInstructionSpecs(LoadedMachineDto machine)
    {
        var specs = new List<InstructionSpec>();
        foreach (var inst in machine.Instructions)
        {
            var instFieldNames = inst.InstructionFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var asmFieldNames = inst.AssemblyFormat.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var instFields = instFieldNames.Select(name =>
            {
                var f = machine.Fields[name];
                return new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue);
            }).ToList();

            var asmFields = asmFieldNames.Skip(1).Select(name =>
            {
                var f = machine.Fields[name];
                return new FieldSpec(f.Name, f.NumBits, f.IsSigned, f.DefaultValue);
            }).ToList();

            specs.Add(new InstructionSpec(inst.Name, inst.Opcode, instFields, asmFields));
        }
        return specs;
    }

    private const int MaxLogChars = 16000;

    private void AppendLog(string message)
    {
        string updated = $"[{DateTime.Now:HH:mm:ss}] {message}\n" + LogOutput;
        LogOutput = updated.Length > MaxLogChars ? updated[..MaxLogChars] : updated;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        return true;
    }
}
