using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

public enum MemoryVarType : byte
{
    Null = 0,
    Number = 1,
    Boolean = 2,
    String = 3,
    Unit = 4
}

/// <summary>
/// Typed runtime value for RW 1.15 VariableScope (defineUnitMemory / setUnitMemory / readUnitMemory).
/// </summary>
public readonly struct MemoryValue
{
    public MemoryVarType Type { get; init; }
    public double NumberVal { get; init; }
    public bool BoolVal { get; init; }
    public string? StringVal { get; init; }
    public int UnitSlot { get; init; }
    public uint UnitGen { get; init; }

    public bool IsNull => Type == MemoryVarType.Null;

    public static readonly MemoryValue Null = new() { Type = MemoryVarType.Null, UnitSlot = -1 };
    public static MemoryValue FromNumber(double v) => new() { Type = MemoryVarType.Number, NumberVal = v, BoolVal = v != 0.0, UnitSlot = -1 };
    public static MemoryValue FromBool(bool v) => new() { Type = MemoryVarType.Boolean, BoolVal = v, NumberVal = v ? 1.0 : 0.0, UnitSlot = -1 };
    public static MemoryValue FromString(string? v) => new() { Type = MemoryVarType.String, StringVal = v ?? "", BoolVal = !string.IsNullOrEmpty(v), UnitSlot = -1 };
    public static MemoryValue FromUnit(int slot, uint gen) => new() { Type = MemoryVarType.Unit, UnitSlot = slot, UnitGen = gen, BoolVal = slot >= 0 };

    public bool AsBool() => Type switch
    {
        MemoryVarType.Boolean => BoolVal,
        MemoryVarType.Number => Math.Abs(NumberVal) > 1e-6,
        MemoryVarType.String => !string.IsNullOrEmpty(StringVal) && !StringVal.Equals("false", StringComparison.OrdinalIgnoreCase),
        MemoryVarType.Unit => UnitSlot >= 0,
        _ => false
    };

    public double AsNumber() => Type switch
    {
        MemoryVarType.Number => NumberVal,
        MemoryVarType.Boolean => BoolVal ? 1.0 : 0.0,
        MemoryVarType.String => double.TryParse(StringVal, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0.0,
        MemoryVarType.Unit => UnitSlot >= 0 ? 1.0 : 0.0,
        _ => 0.0
    };

    public string AsString() => Type switch
    {
        MemoryVarType.String => StringVal ?? "",
        MemoryVarType.Number => NumberVal.ToString("0.######", CultureInfo.InvariantCulture),
        MemoryVarType.Boolean => BoolVal ? "true" : "false",
        MemoryVarType.Unit => UnitSlot >= 0 ? $"unit#{UnitSlot}" : "null",
        _ => ""
    };

    public static MemoryVarType ParseTypeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return MemoryVarType.Null;
        return raw.Trim().ToLowerInvariant() switch
        {
            "number" or "float" or "int" => MemoryVarType.Number,
            "bool" or "boolean" => MemoryVarType.Boolean,
            "string" or "str" => MemoryVarType.String,
            "unit" => MemoryVarType.Unit,
            _ => MemoryVarType.Null
        };
    }

    public static MemoryValue DefaultForType(MemoryVarType t) => t switch
    {
        MemoryVarType.Number => FromNumber(0.0),
        MemoryVarType.Boolean => FromBool(false),
        MemoryVarType.String => FromString(""),
        MemoryVarType.Unit => new MemoryValue { Type = MemoryVarType.Unit, UnitSlot = -1, UnitGen = 0 },
        _ => Null
    };
}

/// <summary>
/// Per-unit VariableScope dictionary implementing Aether Crown 1.15 unit memory semantics.
/// </summary>
public sealed class UnitMemoryStore
{
    private readonly Dictionary<string, MemoryVarType> _schema = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MemoryValue> _values = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _values.Count;

    public void DefineFromSpec(string? defineSpec)
    {
        if (string.IsNullOrWhiteSpace(defineSpec)) return;
        foreach (string entry in RwIniDocument.SplitCommaList(defineSpec))
        {
            string[] parts = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2) continue;
            MemoryVarType vType = MemoryValue.ParseTypeName(parts[0]);
            if (vType == MemoryVarType.Null) continue;
            string varName = parts[1].Trim();
            if (string.IsNullOrEmpty(varName)) continue;

            _schema[varName] = vType;
            if (!_values.ContainsKey(varName))
                _values[varName] = MemoryValue.DefaultForType(vType);
        }
    }

    public MemoryValue Read(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return MemoryValue.Null;
        if (_values.TryGetValue(name.Trim(), out MemoryValue v)) return v;
        if (_schema.TryGetValue(name.Trim(), out MemoryVarType t)) return MemoryValue.DefaultForType(t);
        return MemoryValue.Null;
    }

    public void Write(string name, MemoryValue value)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        string clean = name.Trim();
        if (_schema.TryGetValue(clean, out MemoryVarType expected) && expected != MemoryVarType.Null && value.Type != expected)
        {
            value = expected switch
            {
                MemoryVarType.Number => MemoryValue.FromNumber(value.AsNumber()),
                MemoryVarType.Boolean => MemoryValue.FromBool(value.AsBool()),
                MemoryVarType.String => MemoryValue.FromString(value.AsString()),
                MemoryVarType.Unit => value.Type == MemoryVarType.Unit ? value : MemoryValue.DefaultForType(MemoryVarType.Unit),
                _ => value
            };
        }
        _values[clean] = value;
    }

    public void ApplyWriteSpec(
        string? writeSpec,
        in LogicEvalContext ctx,
        Func<string, (int Slot, uint Gen)>? resolveUnitRef = null)
    {
        if (string.IsNullOrWhiteSpace(writeSpec)) return;

        foreach (string stmt in SplitTopLevelStatements(writeSpec))
        {
            int eq = FindAssignmentEquals(stmt);
            if (eq <= 0) continue;

            string lhs = stmt[..eq].Trim();
            string rhs = stmt[(eq + 1)..].Trim();
            if (string.IsNullOrEmpty(lhs)) continue;

            MemoryVarType expected = _schema.TryGetValue(lhs, out MemoryVarType st)
                ? st
                : (_values.TryGetValue(lhs, out MemoryValue cur) ? cur.Type : MemoryVarType.Null);

            MemoryValue evaluated = EvaluateRhs(rhs, expected, in ctx, resolveUnitRef);
            Write(lhs, evaluated);
        }
    }

    private static MemoryValue EvaluateRhs(
        string rhs,
        MemoryVarType expected,
        in LogicEvalContext ctx,
        Func<string, (int Slot, uint Gen)>? resolveUnitRef)
    {
        if (rhs.Equals("null", StringComparison.OrdinalIgnoreCase))
            return expected == MemoryVarType.Unit ? MemoryValue.DefaultForType(MemoryVarType.Unit) : MemoryValue.Null;

        if ((rhs.StartsWith('\'') && rhs.EndsWith('\'') && rhs.Length >= 2) ||
            (rhs.StartsWith('"') && rhs.EndsWith('"') && rhs.Length >= 2))
            return MemoryValue.FromString(rhs[1..^1]);

        if (expected == MemoryVarType.Unit)
        {
            if (resolveUnitRef != null)
            {
                var (slot, gen) = resolveUnitRef(rhs);
                return MemoryValue.FromUnit(slot, gen);
            }
            return MemoryValue.DefaultForType(MemoryVarType.Unit);
        }

        if (expected == MemoryVarType.Boolean ||
            rhs.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            rhs.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            LogicBoolean? lb = LogicBoolean.TryParse(rhs);
            return MemoryValue.FromBool(lb != null && lb.Evaluate(in ctx));
        }

        if (expected == MemoryVarType.String)
        {
            LogicBoolean? lb = LogicBoolean.TryParse(rhs);
            string? str = lb?.EvaluateString(in ctx);
            return MemoryValue.FromString(str ?? rhs);
        }

        if (double.TryParse(rhs, NumberStyles.Float, CultureInfo.InvariantCulture, out double lit))
            return MemoryValue.FromNumber(lit);

        LogicBoolean? expr = LogicBoolean.TryParse(rhs);
        if (expr != null)
        {
            string? sVal = expr.EvaluateString(in ctx);
            if (expected == MemoryVarType.Null && sVal != null)
                return MemoryValue.FromString(sVal);
            return MemoryValue.FromNumber(expr.EvaluateNumber(in ctx));
        }

        return MemoryValue.FromString(rhs);
    }

    private static List<string> SplitTopLevelStatements(string input)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        char quote = '\0';
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if ((c == ',' || c == '\n') && depth == 0)
            {
                string part = input[start..i].Trim();
                if (part.Length > 0) list.Add(part);
                start = i + 1;
            }
        }
        if (start < input.Length)
        {
            string tail = input[start..].Trim();
            if (tail.Length > 0) list.Add(tail);
        }
        return list;
    }

    private static int FindAssignmentEquals(string stmt)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = 0; i < stmt.Length; i++)
        {
            char c = stmt[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == '=' && depth == 0)
            {
                bool prevOp = i > 0 && stmt[i - 1] is '=' or '!' or '<' or '>';
                bool nextEq = i + 1 < stmt.Length && stmt[i + 1] == '=';
                if (!prevOp && !nextEq) return i;
            }
        }
        return -1;
    }

    public void ExportState(System.IO.BinaryWriter bw, System.Collections.Generic.IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(_schema.Count);
        foreach (var kv in _schema)
        {
            bw.Write(kv.Key);
            bw.Write((byte)kv.Value);
        }
        bw.Write(_values.Count);
        foreach (var kv in _values)
        {
            bw.Write(kv.Key);
            MemoryValue mv = kv.Value;
            bw.Write((byte)mv.Type);
            bw.Write(mv.NumberVal);
            bw.Write(mv.BoolVal);
            bw.Write(mv.StringVal ?? "");
            int mappedSlot = (mv.Type == MemoryVarType.Unit && mv.UnitSlot >= 0 && slotToIdx.TryGetValue(mv.UnitSlot, out int sIdx)) ? sIdx : -1;
            bw.Write(mappedSlot);
        }
    }

    public void ImportState(System.IO.BinaryReader br, Func<int, (int Slot, uint Gen)> resolveSavedIdx)
    {
        _schema.Clear();
        int scCount = br.ReadInt32();
        for (int i = 0; i < scCount; i++)
            _schema[br.ReadString()] = (MemoryVarType)br.ReadByte();

        _values.Clear();
        int valCount = br.ReadInt32();
        for (int i = 0; i < valCount; i++)
        {
            string k = br.ReadString();
            var t = (MemoryVarType)br.ReadByte();
            double num = br.ReadDouble();
            bool b = br.ReadBoolean();
            string s = br.ReadString();
            int savedIdx = br.ReadInt32();
            int uSlot = -1;
            uint uGen = 0u;
            if (t == MemoryVarType.Unit && savedIdx >= 0)
                (uSlot, uGen) = resolveSavedIdx(savedIdx);

            _values[k] = new MemoryValue
            {
                Type = t,
                NumberVal = num,
                BoolVal = b,
                StringVal = s,
                UnitSlot = uSlot,
                UnitGen = uGen
            };
        }
    }
}
