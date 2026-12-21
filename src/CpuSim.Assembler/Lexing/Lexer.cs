using System.Globalization;

namespace CpuSim.Assembler.Lexing;

public enum TokenKind { Symbol, Number, Label, Pseudo, StringLiteral, Punct, NewLine, Eof }

public readonly record struct Token(TokenKind Kind, string Text, int Line, int Column);

public sealed record PunctConfig(
    char CommentChar = ';',
    char LabelChar = ':',
    char PseudoChar = '.'
);

public sealed class Lexer
{
    private readonly PunctConfig _cfg;
    public Lexer(PunctConfig? cfg = null) => _cfg = cfg ?? new PunctConfig();

    public List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var lines = source.Replace("\r\n", "\n").Split('\n');

        for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
        {
            string line = lines[lineIdx];
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == _cfg.CommentChar) break;

                int startCol = i + 1;
                if (c == '"')
                {
                    int end = line.IndexOf('"', i + 1);
                    if (end < 0) throw new FormatException($"Line {lineIdx + 1}: Unterminated string literal.");
                    tokens.Add(new Token(TokenKind.StringLiteral, line[(i + 1)..end], lineIdx + 1, startCol));
                    i = end + 1;
                    continue;
                }

                if (c == _cfg.PseudoChar)
                {
                    int start = i++;
                    while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != _cfg.CommentChar) i++;
                    tokens.Add(new Token(TokenKind.Pseudo, line[start..i], lineIdx + 1, startCol));
                    continue;
                }

                int tokStart = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != _cfg.CommentChar) i++;
                string word = line[tokStart..i];

                if (word.EndsWith(_cfg.LabelChar))
                    tokens.Add(new Token(TokenKind.Label, word[..^1], lineIdx + 1, startCol));
                else if (TryParseLiteral(word, out _))
                    tokens.Add(new Token(TokenKind.Number, word, lineIdx + 1, startCol));
                else
                    tokens.Add(new Token(TokenKind.Symbol, word, lineIdx + 1, startCol));
            }
            tokens.Add(new Token(TokenKind.NewLine, "\n", lineIdx + 1, line.Length + 1));
        }

        tokens.Add(new Token(TokenKind.Eof, "", lines.Length, 1));
        return tokens;
    }

    public static bool TryParseLiteral(string text, out long value)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        if (text.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            try { value = Convert.ToInt64(text[2..], 2); return true; }
            catch { value = 0; return false; }
        }
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
