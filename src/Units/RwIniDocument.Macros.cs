using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AetherCrown.Units;

public sealed partial class RwIniDocument
{
    private static void ResolveIntraSectionCopies(RwIniDocument doc)
    {
        // Up to 4 passes to resolve chained copyFrom inside the same file
        var keys = new List<string>(doc.Sections.Keys);
        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            foreach (string secName in keys)
            {
                var sec = doc.Sections[secName];

                if (sec.TryGetValue("@copyFromSection", out string? listStr) && !string.IsNullOrWhiteSpace(listStr))
                {
                    foreach (string srcName in SplitCommaList(listStr))
                    {
                        if (doc.Sections.TryGetValue(srcName, out var srcSec))
                        {
                            foreach (var kv in srcSec)
                            {
                                if ((!kv.Key.StartsWith('@') || kv.Key.StartsWith("@define:", StringComparison.OrdinalIgnoreCase)) &&
                                    !sec.ContainsKey(kv.Key))
                                    sec[kv.Key] = kv.Value;
                            }
                        }
                    }
                    sec.Remove("@copyFromSection");
                    changed = true;
                }

                if (!secName.Equals("core", StringComparison.OrdinalIgnoreCase) &&
                    sec.TryGetValue("copyFrom", out string? copyTarget) &&
                    !string.IsNullOrWhiteSpace(copyTarget))
                {
                    string prefix = GetSectionPrefix(secName);
                    foreach (string rawRef in SplitCommaList(copyTarget))
                    {
                        string resolvedSecName = doc.Sections.ContainsKey(rawRef)
                            ? rawRef
                            : (!string.IsNullOrEmpty(prefix) ? $"{prefix}_{rawRef}" : rawRef);

                        if (doc.Sections.TryGetValue(resolvedSecName, out var srcSec))
                        {
                            foreach (var kv in srcSec)
                            {
                                if (!kv.Key.Equals("copyFrom", StringComparison.OrdinalIgnoreCase) &&
                                    !kv.Key.StartsWith('@') &&
                                    !sec.ContainsKey(kv.Key))
                                {
                                    sec[kv.Key] = kv.Value;
                                }
                            }
                        }
                    }
                    sec.Remove("copyFrom");
                    changed = true;
                }
            }
            if (!changed) break;
        }
    }

    private static void EvaluateTemplates(RwIniDocument doc)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            bool anyReplaced = false;
            foreach (var sec in doc.Sections)
            {
                var kvCopy = new List<KeyValuePair<string, string>>(sec.Value);
                foreach (var kv in kvCopy)
                {
                    if (!kv.Value.Contains("${", StringComparison.Ordinal))
                        continue;

                    string evaluated = ExpandTemplateString(kv.Value, sec.Value, doc);
                    if (!string.Equals(evaluated, kv.Value, StringComparison.Ordinal))
                    {
                        sec.Value[kv.Key] = evaluated;
                        anyReplaced = true;
                    }
                }
            }
            if (!anyReplaced) break;
        }
    }

    private static string ExpandTemplateString(string input, Dictionary<string, string> curSec, RwIniDocument doc)
    {
        var sb = new StringBuilder(input.Length);
        int pos = 0;
        while (pos < input.Length)
        {
            int start = input.IndexOf("${", pos, StringComparison.Ordinal);
            if (start < 0)
            {
                sb.Append(input, pos, input.Length - pos);
                break;
            }

            sb.Append(input, pos, start - pos);
            int end = input.IndexOf('}', start + 2);
            if (end < 0)
            {
                sb.Append(input, start, input.Length - start);
                break;
            }

            string expr = input[(start + 2)..end].Trim();
            sb.Append(EvaluateExpression(expr, curSec, doc));
            pos = end + 1;
        }
        return sb.ToString();
    }

    private static string EvaluateExpression(string expr, Dictionary<string, string> curSec, RwIniDocument doc)
    {
        // Direct lookup: ${var}, ${section.key}, ${core.key}
        if (TryResolveSymbol(expr, curSec, doc, out string direct))
            return direct;

        // Simple arithmetic with symbols replaced
        try
        {
            int p = 0;
            double val = ParseAddSub(expr, ref p, curSec, doc);
            if (p >= expr.TrimEnd().Length)
                return val.ToString("0.######", CultureInfo.InvariantCulture);
        }
        catch
        {
            // Fallback to resolved symbol or raw string
        }

        return expr;
    }

    private static bool TryResolveSymbol(string token, Dictionary<string, string> curSec, RwIniDocument doc, out string value)
    {
        token = token.Trim();
        if (curSec.TryGetValue("@define:" + token, out string? secDefVal))
        {
            value = secDefVal;
            return true;
        }
        if (doc.Defines.TryGetValue(token, out string? defVal))
        {
            value = defVal;
            return true;
        }

        int dot = token.IndexOf('.');
        if (dot > 0)
        {
            string secRef = token[..dot].Trim();
            string keyRef = token[(dot + 1)..].Trim();
            if (secRef.Equals("section", StringComparison.OrdinalIgnoreCase))
            {
                if (curSec.TryGetValue(keyRef, out string? sv))
                {
                    value = sv;
                    return true;
                }
            }
            else if (doc.Sections.TryGetValue(secRef, out var targetSec) && targetSec.TryGetValue(keyRef, out string? sv))
            {
                value = sv;
                return true;
            }
        }
        else if (curSec.TryGetValue(token, out string? localVal))
        {
            value = localVal;
            return true;
        }

        value = "";
        return false;
    }

    private static double ParseAddSub(string s, ref int i, Dictionary<string, string> curSec, RwIniDocument doc)
    {
        double left = ParseMulDiv(s, ref i, curSec, doc);
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) break;
            char op = s[i];
            if (op != '+' && op != '-') break;
            i++;
            double right = ParseMulDiv(s, ref i, curSec, doc);
            left = op == '+' ? left + right : left - right;
        }
        return left;
    }

    private static double ParseMulDiv(string s, ref int i, Dictionary<string, string> curSec, RwIniDocument doc)
    {
        double left = ParsePrimary(s, ref i, curSec, doc);
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) break;
            char op = s[i];
            if (op != '*' && op != '/') break;
            i++;
            double right = ParsePrimary(s, ref i, curSec, doc);
            left = op == '*' ? left * right : (Math.Abs(right) > 1e-9 ? left / right : 0.0);
        }
        return left;
    }

    private static double ParsePrimary(string s, ref int i, Dictionary<string, string> curSec, RwIniDocument doc)
    {
        SkipWs(s, ref i);
        if (i >= s.Length) throw new FormatException("Unexpected end");

        if (s[i] == '(')
        {
            i++;
            double inner = ParseAddSub(s, ref i, curSec, doc);
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ')') i++;
            return inner;
        }

        if (s[i] == '-')
        {
            i++;
            return -ParsePrimary(s, ref i, curSec, doc);
        }

        int start = i;
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '+' && s[i] != '-' && s[i] != '*' && s[i] != '/' && s[i] != ')')
            i++;

        string tok = s[start..i];
        if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
            return num;

        if (TryResolveSymbol(tok, curSec, doc, out string symVal) &&
            double.TryParse(symVal, NumberStyles.Float, CultureInfo.InvariantCulture, out double symNum))
            return symNum;

        throw new FormatException($"Unresolved numeric symbol '{tok}'");
    }

    private static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }
}
