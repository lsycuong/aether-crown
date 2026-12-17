using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

/// <summary>
/// Per-unit / per-world evaluation context for Aether Crown LogicBoolean expressions.
/// </summary>
public readonly struct LogicEvalContext
{
    public int Slot { get; init; }
    public int TeamId { get; init; }

    public float Hp { get; init; }
    public float MaxHp { get; init; }
    public float Shield { get; init; }
    public float MaxShield { get; init; }
    public float Energy { get; init; }
    public float MaxEnergy { get; init; }
    public int Ammo { get; init; }
    public int QueuedAmmo { get; init; }
    public float TimeAliveSeconds { get; init; }
    public uint FlagsMask { get; init; }
    public float BuildProgress { get; init; }
    public float Height { get; init; }

    public bool IsOverWater { get; init; }
    public bool IsOverLiquid { get; init; }
    public bool IsUnderwater { get; init; }
    public bool IsFlying { get; init; }
    public bool IsMoving { get; init; }
    public bool IsAttacking { get; init; }
    public bool HasParent { get; init; }
    public int ParentSlot { get; init; }
    public bool NukesEnabled { get; init; }
    public int MapWidth { get; init; }
    public int MapHeight { get; init; }
    public int TransportCount { get; init; }
    public int QueueSize { get; init; }
    public bool Completed => BuildProgress >= 1f;

    public string? EventMessageTag { get; init; }
    public double EventDataNumber { get; init; }

    public IReadOnlyCollection<string>? Tags { get; init; }
    public Func<string, float>? GetCustomResource { get; init; }
    public Func<string, float>? GetGlobalResource { get; init; }
    public Func<string, MemoryValue>? ReadUnitMemory { get; init; }
    public Func<int, uint, (bool Valid, LogicEvalContext Ctx)>? ResolveUnitByHandle { get; init; }
    public Func<string?, bool, int>? GetQueueSize { get; init; }
    public Func<string?, string?, int>? CountAttachedUnits { get; init; }
    public Func<bool, bool, string?, float, bool, int>? CountTeamUnits { get; init; } // (isAlly, isOwnTeamOnly, withTag, withinRange, incompleteBuildings)
    public Func<(bool Valid, LogicEvalContext Ctx)>? ResolveParent { get; init; }
    public Func<string?, string?, (bool Valid, LogicEvalContext Ctx)>? ResolveAttachment { get; init; }

    public LogicEvalContext(IReadOnlyCollection<string>? tags) : this()
    {
        Tags = tags;
    }

    public LogicEvalContext(
        float hp,
        float maxHp,
        float shield,
        float maxShield,
        float energy,
        float maxEnergy,
        int ammo,
        int queuedAmmo,
        float timeAliveSeconds,
        uint flagsMask,
        bool isOverWater,
        bool isOverLiquid,
        bool isFlying,
        bool isMoving,
        bool isAttacking,
        bool hasParent,
        bool nukesEnabled,
        int transportCount,
        int queueSize,
        IReadOnlyCollection<string>? tags = null,
        int slot = -1,
        int teamId = 0,
        float buildProgress = 1f,
        float height = 0f,
        bool isUnderwater = false,
        int parentSlot = -1,
        int mapWidth = 100,
        int mapHeight = 100,
        string? eventMessageTag = null,
        double eventDataNumber = 0.0,
        Func<string, float>? getCustomResource = null,
        Func<string?, bool, int>? getQueueSize = null,
        Func<string?, string?, int>? countAttachedUnits = null,
        Func<bool, bool, string?, float, bool, int>? countTeamUnits = null,
        Func<(bool Valid, LogicEvalContext Ctx)>? resolveParent = null,
        Func<string?, string?, (bool Valid, LogicEvalContext Ctx)>? resolveAttachment = null)
    {
        Slot = slot;
        TeamId = teamId;
        Hp = hp;
        MaxHp = maxHp;
        Shield = shield;
        MaxShield = maxShield;
        Energy = energy;
        MaxEnergy = maxEnergy;
        Ammo = ammo;
        QueuedAmmo = queuedAmmo;
        TimeAliveSeconds = timeAliveSeconds;
        FlagsMask = flagsMask;
        BuildProgress = buildProgress;
        Height = height;
        IsOverWater = isOverWater;
        IsOverLiquid = isOverLiquid;
        IsUnderwater = isUnderwater;
        IsFlying = isFlying;
        IsMoving = isMoving;
        IsAttacking = isAttacking;
        HasParent = hasParent;
        ParentSlot = parentSlot;
        NukesEnabled = nukesEnabled;
        MapWidth = mapWidth;
        MapHeight = mapHeight;
        TransportCount = transportCount;
        QueueSize = queueSize;
        Tags = tags;
        EventMessageTag = eventMessageTag;
        EventDataNumber = eventDataNumber;
        GetCustomResource = getCustomResource;
        GetQueueSize = getQueueSize;
        CountAttachedUnits = countAttachedUnits;
        CountTeamUnits = countTeamUnits;
        ResolveParent = resolveParent;
        ResolveAttachment = resolveAttachment;
    }

    public bool HasTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || Tags == null) return false;
        foreach (string t in Tags)
        {
            if (t.Equals(tag, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public float ReadResource(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0f;
        if (name.Equals("hp", StringComparison.OrdinalIgnoreCase)) return Hp;
        if (name.Equals("shield", StringComparison.OrdinalIgnoreCase)) return Shield;
        if (name.Equals("energy", StringComparison.OrdinalIgnoreCase)) return Energy;
        if (name.Equals("ammo", StringComparison.OrdinalIgnoreCase)) return Ammo;
        return GetCustomResource != null ? GetCustomResource(name) : 0f;
    }
}

/// <summary>
/// Compiled AST and evaluator for Aether Crown LogicBoolean and numeric expressions.
/// </summary>
public sealed partial class LogicBoolean
{
    public string Source { get; }
    private readonly Node _root;

    private LogicBoolean(string source, Node root)
    {
        Source = source;
        _root = root;
    }

    public bool Evaluate(in LogicEvalContext ctx) => _root.EvalBool(in ctx);

    public double EvaluateNumber(in LogicEvalContext ctx) => _root.EvalNumber(in ctx);

    public string? EvaluateString(in LogicEvalContext ctx) => _root.EvalString(in ctx);

    public static LogicBoolean? TryParse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim();
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase))
            return new LogicBoolean(s, new ConstBoolNode(true));
        if (s.Equals("false", StringComparison.OrdinalIgnoreCase))
            return new LogicBoolean(s, new ConstBoolNode(false));

        if (s.StartsWith("if ", StringComparison.OrdinalIgnoreCase))
            s = s[3..].Trim();
        else if (s.StartsWith("if(", StringComparison.OrdinalIgnoreCase))
            s = s[2..].Trim();

        try
        {
            List<Token> tokens = Tokenize(s);
            int idx = 0;
            Node root = ParseOr(tokens, ref idx);
            return new LogicBoolean(raw.Trim(), root);
        }
        catch
        {
            return new LogicBoolean(raw.Trim(), new ConstBoolNode(true));
        }
    }

    public static double EvaluateNumberOrDefault(string? raw, in LogicEvalContext ctx, double fallback = 0.0)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string t = raw.Trim();
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double literal))
            return literal;
        LogicBoolean? parsed = TryParse(t);
        return parsed != null ? parsed.EvaluateNumber(in ctx) : fallback;
    }

    // ---------------------------------------------------------
    // Core AST Nodes
    // ---------------------------------------------------------
    private abstract class Node
    {
        public abstract bool EvalBool(in LogicEvalContext ctx);
        public virtual double EvalNumber(in LogicEvalContext ctx) => EvalBool(in ctx) ? 1.0 : 0.0;
        public virtual string? EvalString(in LogicEvalContext ctx) => null;
    }

    private sealed class ConstBoolNode(bool v) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => v;
        public override double EvalNumber(in LogicEvalContext ctx) => v ? 1.0 : 0.0;
    }

    private sealed class NumberLitNode(double v) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => v != 0.0;
        public override double EvalNumber(in LogicEvalContext ctx) => v;
    }

    private sealed class StringLitNode(string s) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => !string.IsNullOrEmpty(s);
        public override double EvalNumber(in LogicEvalContext ctx)
            => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : 0.0;
        public override string EvalString(in LogicEvalContext ctx) => s;
    }

    private sealed class NotNode(Node inner) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => !inner.EvalBool(in ctx);
    }

    private sealed class NegNode(Node inner) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => -inner.EvalNumber(in ctx) != 0.0;
        public override double EvalNumber(in LogicEvalContext ctx) => -inner.EvalNumber(in ctx);
    }

    private sealed class AndNode(Node a, Node b) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => a.EvalBool(in ctx) && b.EvalBool(in ctx);
    }

    private sealed class OrNode(Node a, Node b) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => a.EvalBool(in ctx) || b.EvalBool(in ctx);
    }

    private sealed class SelectNode(Node cond, Node a, Node b) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx)
            => cond.EvalBool(in ctx) ? a.EvalBool(in ctx) : b.EvalBool(in ctx);
        public override double EvalNumber(in LogicEvalContext ctx)
            => cond.EvalBool(in ctx) ? a.EvalNumber(in ctx) : b.EvalNumber(in ctx);
        public override string? EvalString(in LogicEvalContext ctx)
            => cond.EvalBool(in ctx) ? a.EvalString(in ctx) : b.EvalString(in ctx);
    }

    private sealed class ArithNode(Node left, string op, Node right) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx) => EvalNumber(in ctx) != 0.0;
        public override double EvalNumber(in LogicEvalContext ctx)
        {
            double l = left.EvalNumber(in ctx);
            double r = right.EvalNumber(in ctx);
            return op switch
            {
                "+" => l + r,
                "-" => l - r,
                "*" => l * r,
                "/" => Math.Abs(r) > 1e-9 ? l / r : 0.0,
                "%" => Math.Abs(r) > 1e-9 ? l % r : 0.0,
                _ => 0.0
            };
        }
    }

    private sealed class CompareNode(Node left, string op, Node right) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx)
        {
            if (op is "==" or "!=")
            {
                string? ls = left.EvalString(in ctx);
                string? rs = right.EvalString(in ctx);
                if (ls != null || rs != null)
                {
                    bool eq = string.Equals(ls ?? left.EvalNumber(in ctx).ToString("0.######", CultureInfo.InvariantCulture),
                                            rs ?? right.EvalNumber(in ctx).ToString("0.######", CultureInfo.InvariantCulture),
                                            StringComparison.OrdinalIgnoreCase);
                    return op == "==" ? eq : !eq;
                }
            }
            double l = left.EvalNumber(in ctx);
            double r = right.EvalNumber(in ctx);
            return op switch
            {
                "==" => Math.Abs(l - r) < 1e-4,
                "!=" => Math.Abs(l - r) >= 1e-4,
                ">" => l > r,
                "<" => l < r,
                ">=" => l >= r,
                "<=" => l <= r,
                _ => false
            };
        }
    }
}
