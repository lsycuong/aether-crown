using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

public sealed partial class LogicBoolean
{
    // ---------------------------------------------------------
    // Tokenizer
    // ---------------------------------------------------------
    private enum TokKind { Ident, Number, StringLit, Op, LParen, RParen, Comma, Dot }
    private readonly record struct Token(TokKind Kind, string Text);

    private static List<Token> Tokenize(string s)
    {
        var list = new List<Token>(24);
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '(') { list.Add(new(TokKind.LParen, "(")); i++; continue; }
            if (c == ')') { list.Add(new(TokKind.RParen, ")")); i++; continue; }
            if (c == ',') { list.Add(new(TokKind.Comma, ",")); i++; continue; }
            if (c == '.') { list.Add(new(TokKind.Dot, ".")); i++; continue; }

            if (c == '\'' || c == '"')
            {
                char q = c;
                i++;
                int start = i;
                while (i < s.Length && s[i] != q) i++;
                list.Add(new(TokKind.StringLit, s[start..i]));
                if (i < s.Length) i++;
                continue;
            }

            if (i + 1 < s.Length)
            {
                string two = s.Substring(i, 2);
                if (two is "==" or "!=" or ">=" or "<=" or "&&" or "||")
                {
                    list.Add(new(TokKind.Op, two));
                    i += 2;
                    continue;
                }
            }

            if (c is '=' or '!' or '>' or '<' or '+' or '*' or '/' or '%')
            {
                list.Add(new(TokKind.Op, c.ToString()));
                i++;
                continue;
            }

            if (c == '-')
            {
                bool unary = list.Count == 0 ||
                             list[^1].Kind is TokKind.Op or TokKind.LParen or TokKind.Comma ||
                             (list[^1].Kind == TokKind.Ident && list[^1].Text.ToLowerInvariant() is "and" or "or" or "not");
                if (unary && i + 1 < s.Length && char.IsDigit(s[i + 1]))
                {
                    int start = i++;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    list.Add(new(TokKind.Number, s[start..i]));
                    continue;
                }
                list.Add(new(TokKind.Op, "-"));
                i++;
                continue;
            }

            if (char.IsDigit(c))
            {
                int start = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                list.Add(new(TokKind.Number, s[start..i]));
                continue;
            }

            int idStart = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
            if (i == idStart) { i++; continue; }
            list.Add(new(TokKind.Ident, s[idStart..i]));
        }
        return list;
    }

    // ---------------------------------------------------------
    // Recursive-descent parser
    // ---------------------------------------------------------
    private static Node ParseOr(List<Token> t, ref int i)
    {
        Node left = ParseAnd(t, ref i);
        while (i < t.Count && ((t[i].Kind == TokKind.Ident && t[i].Text.Equals("or", StringComparison.OrdinalIgnoreCase)) ||
                               (t[i].Kind == TokKind.Op && t[i].Text == "||")))
        {
            i++;
            left = new OrNode(left, ParseAnd(t, ref i));
        }
        return left;
    }

    private static Node ParseAnd(List<Token> t, ref int i)
    {
        Node left = ParseCompare(t, ref i);
        while (i < t.Count && ((t[i].Kind == TokKind.Ident && t[i].Text.Equals("and", StringComparison.OrdinalIgnoreCase)) ||
                               (t[i].Kind == TokKind.Op && t[i].Text == "&&")))
        {
            i++;
            left = new AndNode(left, ParseCompare(t, ref i));
        }
        return left;
    }

    private static Node ParseCompare(List<Token> t, ref int i)
    {
        Node left = ParseAddSub(t, ref i);
        while (i < t.Count && t[i].Kind == TokKind.Op && t[i].Text is "==" or "!=" or ">" or "<" or ">=" or "<=")
        {
            string op = t[i++].Text;
            Node right = ParseAddSub(t, ref i);
            left = new CompareNode(left, op, right);
        }
        return left;
    }

    private static Node ParseAddSub(List<Token> t, ref int i)
    {
        Node left = ParseMulDiv(t, ref i);
        while (i < t.Count && t[i].Kind == TokKind.Op && t[i].Text is "+" or "-")
        {
            string op = t[i++].Text;
            Node right = ParseMulDiv(t, ref i);
            left = new ArithNode(left, op, right);
        }
        return left;
    }

    private static Node ParseMulDiv(List<Token> t, ref int i)
    {
        Node left = ParseUnary(t, ref i);
        while (i < t.Count && t[i].Kind == TokKind.Op && t[i].Text is "*" or "/" or "%")
        {
            string op = t[i++].Text;
            Node right = ParseUnary(t, ref i);
            left = new ArithNode(left, op, right);
        }
        return left;
    }

    private static Node ParseUnary(List<Token> t, ref int i)
    {
        if (i < t.Count && ((t[i].Kind == TokKind.Ident && t[i].Text.Equals("not", StringComparison.OrdinalIgnoreCase)) ||
                            (t[i].Kind == TokKind.Op && t[i].Text == "!")))
        {
            i++;
            return new NotNode(ParseUnary(t, ref i));
        }
        if (i < t.Count && t[i].Kind == TokKind.Op && t[i].Text == "-")
        {
            i++;
            return new NegNode(ParseUnary(t, ref i));
        }
        return ParsePrimary(t, ref i);
    }

    private static Node ParsePrimary(List<Token> t, ref int i)
    {
        if (i >= t.Count) return new ConstBoolNode(true);

        if (t[i].Kind == TokKind.LParen)
        {
            i++;
            Node inner = ParseOr(t, ref i);
            if (i < t.Count && t[i].Kind == TokKind.RParen) i++;
            return inner;
        }

        if (t[i].Kind == TokKind.Number)
        {
            double.TryParse(t[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double num);
            i++;
            return new NumberLitNode(num);
        }

        if (t[i].Kind == TokKind.StringLit)
        {
            string str = t[i++].Text;
            return new StringLitNode(str);
        }

        if (t[i].Kind == TokKind.Ident)
        {
            string head = t[i].Text;
            if (head.Equals("true", StringComparison.OrdinalIgnoreCase)) { i++; return new ConstBoolNode(true); }
            if (head.Equals("false", StringComparison.OrdinalIgnoreCase)) { i++; return new ConstBoolNode(false); }

            // select(cond, trueVal, falseVal)
            if (head.Equals("select", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < t.Count && t[i + 1].Kind == TokKind.LParen)
            {
                i += 2;
                Node cond = ParseOr(t, ref i);
                if (i < t.Count && t[i].Kind == TokKind.Comma) i++;
                Node valA = ParseOr(t, ref i);
                if (i < t.Count && t[i].Kind == TokKind.Comma) i++;
                Node valB = ParseOr(t, ref i);
                if (i < t.Count && t[i].Kind == TokKind.RParen) i++;
                return new SelectNode(cond, valA, valB);
            }

            // Build chained access path: e.g. self.attachment(slot='X').hasFlag(id=1) or self.resource.slotid
            var chain = new List<ChainSegment>(3);
            while (i < t.Count && t[i].Kind == TokKind.Ident)
            {
                string segName = t[i++].Text;
                Dictionary<string, string>? segArgs = null;
                string? firstPosArg = null;
                if (i < t.Count && t[i].Kind == TokKind.LParen)
                {
                    (segArgs, firstPosArg) = ParseCallArgs(t, ref i);
                }
                chain.Add(new ChainSegment(segName, segArgs, firstPosArg));
                if (i < t.Count && t[i].Kind == TokKind.Dot)
                {
                    i++;
                    continue;
                }
                break;
            }
            return new ChainNode(chain);
        }

        i++;
        return new ConstBoolNode(true);
    }

    private static (Dictionary<string, string> Named, string? Positional) ParseCallArgs(List<Token> t, ref int i)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? positional = null;
        if (i >= t.Count || t[i].Kind != TokKind.LParen)
            return (args, positional);
        i++; // skip '('
        int depth = 1;
        while (i < t.Count && depth > 0)
        {
            if (t[i].Kind == TokKind.RParen) { depth--; i++; break; }
            if (t[i].Kind == TokKind.Comma) { i++; continue; }

            if (i + 2 < t.Count && t[i].Kind == TokKind.Ident && t[i + 1].Kind == TokKind.Op && t[i + 1].Text == "=")
            {
                string k = t[i].Text;
                i += 2;
                if (i < t.Count && t[i].Kind != TokKind.Comma && t[i].Kind != TokKind.RParen)
                    args[k] = t[i++].Text;
            }
            else
            {
                if (positional == null && t[i].Kind is TokKind.Ident or TokKind.StringLit or TokKind.Number)
                    positional = t[i].Text;
                i++;
            }
        }
        return (args, positional);
    }
}
