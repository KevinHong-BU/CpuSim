using System.Text;
using CpuSim.Assembler.Lexing;

namespace CpuSim.Assembler;

public sealed record FieldSpec(string Name, int NumBits, bool IsSigned, long DefaultValue = 0);

public sealed record InstructionSpec(
    string Name,
    ulong Opcode,
    IReadOnlyList<FieldSpec> InstructionFields,
    IReadOnlyList<FieldSpec> AssemblyFields
)
{
    public int TotalBits => InstructionFields.Sum(f => f.NumBits);
    public int ByteSize(int cellSizeBits) => (TotalBits + cellSizeBits - 1) / cellSizeBits;
}

public sealed record AssembledProgram(
    byte[] Image,
    IReadOnlyDictionary<string, int> Symbols,
    IReadOnlyDictionary<int, int> AddressToSourceLine
);

public sealed class Assembler
{
    private readonly Dictionary<string, InstructionSpec> _isa;
    private readonly int _cellSizeBits;
    private readonly Lexer _lexer;

    public Assembler(IEnumerable<InstructionSpec> isa, int cellSizeBits = 8, PunctConfig? punct = null)
    {
        _isa = isa.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        _cellSizeBits = cellSizeBits;
        _lexer = new Lexer(punct);
    }

    public AssembledProgram Assemble(string source, IDictionary<string, long>? globalEqus = null)
    {
        var tokens = _lexer.Tokenize(source);
        var lines = SplitLines(tokens);

        var symbols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var equs = new Dictionary<string, long>(globalEqus ?? new Dictionary<string, long>(), StringComparer.OrdinalIgnoreCase);
        var addrToLine = new Dictionary<int, int>();

        int pc = 0;
        var parsedLines = new List<(int SourceLine, int Address, List<Token> Stmt)>();

        foreach (var line in lines)
        {
            if (line.Count == 0) continue;
            int idx = 0;

            if (line.Count >= 3 && line[1].Kind == TokenKind.Symbol &&
                line[1].Text.Equals("EQU", StringComparison.OrdinalIgnoreCase))
            {
                equs[line[0].Text] = ResolveConstant(line[2].Text, equs);
                continue;
            }

            while (idx < line.Count && line[idx].Kind == TokenKind.Label)
            {
                symbols[line[idx].Text] = pc;
                idx++;
            }
            if (idx >= line.Count) continue;

            var stmt = line[idx..];
            parsedLines.Add((stmt[0].Line, pc, stmt));
            addrToLine[pc] = stmt[0].Line;

            if (stmt[0].Kind == TokenKind.Pseudo)
            {
                if (stmt[0].Text.Equals(".data", StringComparison.OrdinalIgnoreCase))
                    pc += (int)ResolveConstant(stmt[1].Text, equs);
                else if (stmt[0].Text.Equals(".ascii", StringComparison.OrdinalIgnoreCase))
                    pc += stmt[1].Text.Length;
            }
            else if (_isa.TryGetValue(stmt[0].Text, out var spec))
            {
                pc += spec.ByteSize(_cellSizeBits);
            }
            else
            {
                throw new InvalidOperationException($"Line {stmt[0].Line}: Unknown mnemonic '{stmt[0].Text}'.");
            }
        }

        var image = new byte[pc];
        foreach (var (_, addr, stmt) in parsedLines)
        {
            if (stmt[0].Kind == TokenKind.Pseudo)
            {
                if (stmt[0].Text.Equals(".data", StringComparison.OrdinalIgnoreCase))
                {
                    int cellCount = (int)ResolveConstant(stmt[1].Text, equs);
                    long initVal = stmt.Count >= 3 ? ResolveOperand(stmt[2].Text, symbols, equs) : 0;
                    WriteBigEndian(image, addr, cellCount, unchecked((ulong)initVal));
                }
                else if (stmt[0].Text.Equals(".ascii", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = Encoding.ASCII.GetBytes(stmt[1].Text);
                    Array.Copy(bytes, 0, image, addr, bytes.Length);
                }
                continue;
            }

            var spec = _isa[stmt[0].Text];
            var operandMap = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
            {
                [spec.InstructionFields[0].Name] = spec.Opcode
            };

            for (int i = 0; i < spec.AssemblyFields.Count; i++)
            {
                var field = spec.AssemblyFields[i];
                long val = (i + 1 < stmt.Count)
                    ? ResolveOperand(stmt[i + 1].Text, symbols, equs)
                    : field.DefaultValue;
                operandMap[field.Name] = unchecked((ulong)val);
            }

            ulong packed = 0;
            foreach (var f in spec.InstructionFields)
            {
                ulong fieldVal = operandMap.TryGetValue(f.Name, out var v) ? v : unchecked((ulong)f.DefaultValue);
                ulong mask = f.NumBits == 64 ? ulong.MaxValue : (1UL << f.NumBits) - 1;
                packed = (packed << f.NumBits) | (fieldVal & mask);
            }

            WriteBigEndian(image, addr, spec.ByteSize(_cellSizeBits), packed);
        }

        return new AssembledProgram(image, symbols, addrToLine);
    }

    private static List<List<Token>> SplitLines(List<Token> tokens)
    {
        var result = new List<List<Token>>();
        var cur = new List<Token>();
        foreach (var t in tokens)
        {
            if (t.Kind is TokenKind.NewLine or TokenKind.Eof)
            {
                if (cur.Count > 0) { result.Add(cur); cur = []; }
            }
            else cur.Add(t);
        }
        return result;
    }

    private static long ResolveConstant(string text, Dictionary<string, long> equs)
        => equs.TryGetValue(text, out var v) ? v
         : Lexer.TryParseLiteral(text, out var lit) ? lit
         : throw new FormatException($"Invalid constant '{text}'.");

    private static long ResolveOperand(string text, Dictionary<string, int> symbols, Dictionary<string, long> equs)
        => symbols.TryGetValue(text, out var addr) ? addr : ResolveConstant(text, equs);

    private static void WriteBigEndian(byte[] buf, int offset, int byteCount, ulong value)
    {
        for (int i = byteCount - 1; i >= 0; i--)
        {
            buf[offset + i] = (byte)(value & 0xFF);
            value >>= 8;
        }
    }
}
