using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

public sealed partial class LogicBoolean
{
    private readonly record struct ChainSegment(string Name, Dictionary<string, string>? Args, string? Positional);

    private sealed class ChainNode(List<ChainSegment> chain) : Node
    {
        public override bool EvalBool(in LogicEvalContext ctx)
        {
            if (EvaluateScopeChain(in ctx, out LogicEvalContext targetCtx, out int termIdx))
            {
                if (termIdx >= chain.Count) return true; // bare unit reference truthiness (e.g. parent or attachment)
                return EvalSegmentBool(chain, termIdx, in targetCtx);
            }
            return false;
        }

        public override double EvalNumber(in LogicEvalContext ctx)
        {
            if (EvaluateScopeChain(in ctx, out LogicEvalContext targetCtx, out int termIdx))
            {
                if (termIdx >= chain.Count) return 1.0;
                return EvalSegmentNumber(chain, termIdx, in targetCtx);
            }
            return 0.0;
        }

        public override string? EvalString(in LogicEvalContext ctx)
        {
            if (EvaluateScopeChain(in ctx, out LogicEvalContext targetCtx, out int termIdx))
            {
                if (termIdx >= chain.Count) return null;
                return EvalSegmentString(chain, termIdx, in targetCtx);
            }
            return null;
        }

        private bool EvaluateScopeChain(in LogicEvalContext root, out LogicEvalContext target, out int index)
        {
            target = root;
            index = 0;

            while (index < chain.Count)
            {
                string seg = chain[index].Name.ToLowerInvariant();
                if (seg == "self")
                {
                    index++;
                    continue;
                }
                if (seg == "parent" && index + 1 <= chain.Count)
                {
                    if (target.ResolveParent == null) return false;
                    var (valid, pCtx) = target.ResolveParent();
                    if (!valid) return false;
                    target = pCtx;
                    index++;
                    continue;
                }
                if (seg == "attachment" && index + 1 < chain.Count)
                {
                    if (target.ResolveAttachment == null) return false;
                    var args = chain[index].Args;
                    string? slot = GetArg(args, "slot") ?? chain[index].Positional;
                    string? tag = GetArg(args, "withTag");
                    var (valid, aCtx) = target.ResolveAttachment(slot, tag);
                    if (!valid) return false;
                    target = aCtx;
                    index++;
                    continue;
                }
                if (seg == "readunitmemory" && index + 1 < chain.Count)
                {
                    MemoryValue mv = ReadMemorySegment(chain[index], in target);
                    if (mv.Type != MemoryVarType.Unit || mv.UnitSlot < 0 || target.ResolveUnitByHandle == null)
                        return false;
                    var (valid, uCtx) = target.ResolveUnitByHandle(mv.UnitSlot, mv.UnitGen);
                    if (!valid) return false;
                    target = uCtx;
                    index++;
                    continue;
                }
                if (seg == "memory" && index + 2 < chain.Count)
                {
                    MemoryValue mv = target.ReadUnitMemory != null ? target.ReadUnitMemory(chain[index + 1].Name) : MemoryValue.Null;
                    if (mv.Type == MemoryVarType.Unit && mv.UnitSlot >= 0 && target.ResolveUnitByHandle != null)
                    {
                        var (valid, uCtx) = target.ResolveUnitByHandle(mv.UnitSlot, mv.UnitGen);
                        if (!valid) return false;
                        target = uCtx;
                        index += 2;
                        continue;
                    }
                }
                break;
            }
            return true;
        }

        private static bool EvalSegmentBool(List<ChainSegment> chain, int idx, in LogicEvalContext ctx)
        {
            ChainSegment seg = chain[idx];
            string fn = seg.Name.ToLowerInvariant();
            var args = seg.Args;

            // Scope prefixes: game.*, eventData*, self.resource.<name>
            if (fn == "game" && idx + 1 < chain.Count)
            {
                string sub = chain[idx + 1].Name.ToLowerInvariant();
                var subArgs = chain[idx + 1].Args;
                return sub switch
                {
                    "nukesenabled" => ctx.NukesEnabled,
                    "mapwidth" => EvalNumberComparison(ctx.MapWidth, subArgs, ctx.MapWidth > 0),
                    "mapheight" => EvalNumberComparison(ctx.MapHeight, subArgs, ctx.MapHeight > 0),
                    _ => true
                };
            }

            if (fn == "globalresource")
            {
                string? gName = idx + 1 < chain.Count ? chain[idx + 1].Name : (GetArg(args, "type") ?? seg.Positional);
                var gArgs = idx + 1 < chain.Count ? chain[idx + 1].Args : args;
                float gVal = (gName != null && ctx.GetGlobalResource != null) ? ctx.GetGlobalResource(gName) : 0f;
                return EvalNumberComparison(gVal, gArgs, gVal > 0f);
            }

            if (fn == "readunitmemory")
            {
                MemoryValue mv = ReadMemorySegment(seg, in ctx);
                return mv.Type == MemoryVarType.Number ? EvalNumberComparison(mv.NumberVal, args, mv.AsBool()) : mv.AsBool();
            }

            if (fn == "memory" && idx + 1 < chain.Count)
            {
                MemoryValue mv = ctx.ReadUnitMemory != null ? ctx.ReadUnitMemory(chain[idx + 1].Name) : MemoryValue.Null;
                return mv.Type == MemoryVarType.Number ? EvalNumberComparison(mv.NumberVal, chain[idx + 1].Args, mv.AsBool()) : mv.AsBool();
            }

            if (fn == "resource")
            {
                if (idx + 1 < chain.Count)
                {
                    string resName = chain[idx + 1].Name;
                    float val = ctx.ReadResource(resName);
                    return EvalNumberComparison(val, chain[idx + 1].Args, val > 0f);
                }
                string? typeArg = GetArg(args, "type") ?? seg.Positional;
                float rVal = typeArg != null ? ctx.ReadResource(typeArg) : 0f;
                return EvalNumberComparison(rVal, args, rVal > 0f);
            }

            switch (fn)
            {
                case "isoverwater":
                case "overwater":
                    return ctx.IsOverWater;
                case "isoverliquid":
                case "overliquid":
                    return ctx.IsOverLiquid || ctx.IsOverWater;
                case "isunderwater":
                    return ctx.IsUnderwater;
                case "isflying":
                case "flying":
                    return ctx.IsFlying;
                case "ismoving":
                    return ctx.IsMoving;
                case "isattacking":
                    return ctx.IsAttacking;
                case "completed":
                case "isbuilt":
                    return ctx.Completed;
                case "nukesenabled":
                    return ctx.NukesEnabled;

                case "height":
                {
                    if (HasBoolArg(args, "underwater", out bool uw) && uw) return ctx.IsUnderwater;
                    if (HasBoolArg(args, "flying", out bool fl) && fl) return ctx.IsFlying;
                    if (HasBoolArg(args, "ground", out bool gr) && gr) return !ctx.IsFlying && !ctx.IsUnderwater;
                    return EvalNumberComparison(ctx.Height, args, ctx.Height > 0f);
                }

                case "hasparent":
                {
                    if (!ctx.HasParent) return false;
                    string? wt = GetArg(args, "withTag");
                    if (!string.IsNullOrEmpty(wt) && ctx.ResolveParent != null)
                    {
                        var (valid, pCtx) = ctx.ResolveParent();
                        return valid && pCtx.HasTag(wt);
                    }
                    return true;
                }

                case "tags":
                {
                    string? inc = GetArg(args, "includes") ?? seg.Positional;
                    return !string.IsNullOrEmpty(inc) && ctx.HasTag(inc);
                }

                case "hasflag":
                {
                    int id = ParseIntArg(args, "id", -1);
                    return id >= 0 && id < 32 && (ctx.FlagsMask & (1u << id)) != 0;
                }

                case "hasmissingflag":
                {
                    int id = ParseIntArg(args, "id", -1);
                    return id >= 0 && id < 32 && (ctx.FlagsMask & (1u << id)) == 0;
                }

                case "hasresources":
                {
                    if (args == null) return true;
                    foreach (var kv in args)
                    {
                        if (double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double req))
                        {
                            if (ctx.ReadResource(kv.Key) < req) return false;
                        }
                    }
                    return true;
                }

                case "eventdata":
                {
                    string? wt = GetArg(args, "withTag") ?? GetArg(args, "name") ?? seg.Positional;
                    if (!string.IsNullOrEmpty(wt))
                    {
                        return !string.IsNullOrEmpty(ctx.EventMessageTag) &&
                               ctx.EventMessageTag.Equals(wt, StringComparison.OrdinalIgnoreCase);
                    }
                    return EvalNumberComparison(ctx.EventDataNumber, args, ctx.EventDataNumber > 0);
                }

                case "queuesize":
                {
                    string? actionTag = GetArg(args, "withActionTag");
                    int qs = ctx.GetQueueSize != null
                        ? ctx.GetQueueSize(actionTag, false)
                        : (string.IsNullOrEmpty(actionTag) ? ctx.QueueSize : 0);
                    if (HasBoolArg(args, "empty", out bool wantEmpty))
                        return wantEmpty ? qs == 0 : qs > 0;
                    return EvalNumberComparison(qs, args, qs > 0);
                }

                case "numberofattachedunits":
                {
                    string? wt = GetArg(args, "withTag");
                    string? slot = GetArg(args, "slot");
                    int cnt = ctx.CountAttachedUnits != null ? ctx.CountAttachedUnits(wt, slot) : 0;
                    return EvalNumberComparison(cnt, args, cnt > 0);
                }

                case "numberofunitsinenemyteam":
                case "numberofunitsinallyteam":
                case "numberofunitsinteam":
                {
                    bool isAlly = fn is "numberofunitsinallyteam" or "numberofunitsinteam";
                    bool ownOnly = fn == "numberofunitsinteam";
                    string? wt = GetArg(args, "withTag");
                    float withinRange = (float)ParseDoubleArg(args, "withinRange", -1.0);
                    bool incomplete = HasBoolArg(args, "incompleteBuildings", out bool ib) && ib;
                    int cnt = ctx.CountTeamUnits != null
                        ? ctx.CountTeamUnits(isAlly, ownOnly, wt, withinRange, incomplete)
                        : 0;
                    return EvalNumberComparison(cnt, args, cnt > 0);
                }

                case "timealive":
                {
                    double val = ctx.TimeAliveSeconds;
                    if (HasDoubleArg(args, "laterThanSeconds", out double lts)) return val > lts;
                    if (HasDoubleArg(args, "withinSeconds", out double ws)) return val <= ws;
                    return EvalNumberComparison(val, args, val > 0);
                }

                case "hp":
                    return EvalNumberComparison(ctx.Hp, args, ctx.Hp > 0f);
                case "maxhp":
                    return EvalNumberComparison(ctx.MaxHp, args, ctx.MaxHp > 0f);
                case "shield":
                    return EvalNumberComparison(ctx.Shield, args, ctx.Shield > 0f);
                case "maxshield":
                    return EvalNumberComparison(ctx.MaxShield, args, ctx.MaxShield > 0f);
                case "energy":
                    return EvalNumberComparison(ctx.Energy, args, ctx.Energy > 0f);
                case "maxenergy":
                    return EvalNumberComparison(ctx.MaxEnergy, args, ctx.MaxEnergy > 0f);
                case "ammo":
                    return EvalNumberComparison(ctx.Ammo, args, ctx.Ammo > 0);
                case "ammoincludingqueued":
                    return EvalNumberComparison(ctx.Ammo + ctx.QueuedAmmo, args, ctx.Ammo + ctx.QueuedAmmo > 0);
                case "transportingcount":
                    return EvalNumberComparison(ctx.TransportCount, args, ctx.TransportCount > 0);

                default:
                    return true;
            }
        }

        private static double EvalSegmentNumber(List<ChainSegment> chain, int idx, in LogicEvalContext ctx)
        {
            ChainSegment seg = chain[idx];
            string fn = seg.Name.ToLowerInvariant();
            var args = seg.Args;

            if (fn == "game" && idx + 1 < chain.Count)
            {
                return chain[idx + 1].Name.ToLowerInvariant() switch
                {
                    "mapwidth" => ctx.MapWidth,
                    "mapheight" => ctx.MapHeight,
                    "nukesenabled" => ctx.NukesEnabled ? 1.0 : 0.0,
                    _ => 0.0
                };
            }

            if (fn == "globalresource")
            {
                string? gName = idx + 1 < chain.Count ? chain[idx + 1].Name : (GetArg(args, "type") ?? seg.Positional);
                return (gName != null && ctx.GetGlobalResource != null) ? ctx.GetGlobalResource(gName) : 0.0;
            }

            if (fn == "readunitmemory")
                return ReadMemorySegment(seg, in ctx).AsNumber();

            if (fn == "memory" && idx + 1 < chain.Count)
                return ctx.ReadUnitMemory != null ? ctx.ReadUnitMemory(chain[idx + 1].Name).AsNumber() : 0.0;

            if (fn == "resource")
            {
                if (idx + 1 < chain.Count) return ctx.ReadResource(chain[idx + 1].Name);
                string? typeArg = GetArg(args, "type") ?? seg.Positional;
                return typeArg != null ? ctx.ReadResource(typeArg) : 0.0;
            }

            return fn switch
            {
                "hp" => ctx.Hp,
                "maxhp" => ctx.MaxHp,
                "shield" => ctx.Shield,
                "maxshield" => ctx.MaxShield,
                "energy" => ctx.Energy,
                "maxenergy" => ctx.MaxEnergy,
                "ammo" => ctx.Ammo,
                "ammoincludingqueued" => ctx.Ammo + ctx.QueuedAmmo,
                "height" => ctx.Height,
                "timealive" => ctx.TimeAliveSeconds,
                "transportingcount" => ctx.TransportCount,
                "eventdata" => ctx.EventDataNumber,
                "queuesize" => ctx.GetQueueSize != null ? ctx.GetQueueSize(GetArg(args, "withActionTag"), false) : ctx.QueueSize,
                "numberofattachedunits" => ctx.CountAttachedUnits != null ? ctx.CountAttachedUnits(GetArg(args, "withTag"), GetArg(args, "slot")) : 0,
                "numberofunitsinenemyteam" => ctx.CountTeamUnits != null
                    ? ctx.CountTeamUnits(false, false, GetArg(args, "withTag"), (float)ParseDoubleArg(args, "withinRange", -1.0), HasBoolArg(args, "incompleteBuildings", out bool ib1) && ib1)
                    : 0,
                "numberofunitsinallyteam" => ctx.CountTeamUnits != null
                    ? ctx.CountTeamUnits(true, false, GetArg(args, "withTag"), (float)ParseDoubleArg(args, "withinRange", -1.0), HasBoolArg(args, "incompleteBuildings", out bool ib2) && ib2)
                    : 0,
                "numberofunitsinteam" => ctx.CountTeamUnits != null
                    ? ctx.CountTeamUnits(true, true, GetArg(args, "withTag"), (float)ParseDoubleArg(args, "withinRange", -1.0), HasBoolArg(args, "incompleteBuildings", out bool ib3) && ib3)
                    : 0,
                _ => EvalSegmentBool(chain, idx, in ctx) ? 1.0 : 0.0
            };
        }

        private static string? EvalSegmentString(List<ChainSegment> chain, int idx, in LogicEvalContext ctx)
        {
            ChainSegment seg = chain[idx];
            string fn = seg.Name.ToLowerInvariant();
            if (fn == "readunitmemory")
            {
                MemoryValue mv = ReadMemorySegment(seg, in ctx);
                return mv.Type == MemoryVarType.String ? mv.AsString() : null;
            }
            if (fn == "memory" && idx + 1 < chain.Count && ctx.ReadUnitMemory != null)
            {
                MemoryValue mv = ctx.ReadUnitMemory(chain[idx + 1].Name);
                return mv.Type == MemoryVarType.String ? mv.AsString() : null;
            }
            return null;
        }

        private static MemoryValue ReadMemorySegment(ChainSegment seg, in LogicEvalContext ctx)
        {
            string? name = GetArg(seg.Args, "name") ?? seg.Positional;
            MemoryVarType reqType = MemoryValue.ParseTypeName(GetArg(seg.Args, "type"));
            MemoryValue mv = (!string.IsNullOrEmpty(name) && ctx.ReadUnitMemory != null)
                ? ctx.ReadUnitMemory(name)
                : MemoryValue.Null;

            if (mv.IsNull)
            {
                string? defRaw = GetArg(seg.Args, "default");
                if (defRaw != null)
                {
                    if (reqType == MemoryVarType.Boolean || defRaw.Equals("true", StringComparison.OrdinalIgnoreCase) || defRaw.Equals("false", StringComparison.OrdinalIgnoreCase))
                        return MemoryValue.FromBool(defRaw.Equals("true", StringComparison.OrdinalIgnoreCase));
                    if (reqType == MemoryVarType.String)
                        return MemoryValue.FromString(defRaw);
                    if (double.TryParse(defRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double dn))
                        return MemoryValue.FromNumber(dn);
                    return MemoryValue.FromString(defRaw);
                }
                return reqType != MemoryVarType.Null ? MemoryValue.DefaultForType(reqType) : MemoryValue.Null;
            }
            return mv;
        }

        private static bool EvalNumberComparison(double val, Dictionary<string, string>? args, bool defaultBool)
        {
            if (args == null || args.Count == 0) return defaultBool;

            bool any = false;
            if (HasDoubleArg(args, "greaterThan", out double gt)) { any = true; if (!(val > gt)) return false; }
            if (HasDoubleArg(args, "lessThan", out double lt)) { any = true; if (!(val < lt)) return false; }
            if (HasDoubleArg(args, "equalTo", out double eq)) { any = true; if (!(Math.Abs(val - eq) < 1e-4)) return false; }
            if (HasDoubleArg(args, "notEqualTo", out double neq)) { any = true; if (!(Math.Abs(val - neq) >= 1e-4)) return false; }
            if (HasDoubleArg(args, "empty", out _) && args.TryGetValue("empty", out string? eRaw))
            {
                any = true;
                bool wantEmpty = eRaw.Equals("true", StringComparison.OrdinalIgnoreCase);
                return wantEmpty ? Math.Abs(val) < 1e-4 : Math.Abs(val) >= 1e-4;
            }
            if (HasBoolArg(args, "full", out bool wantFull))
            {
                any = true;
                return wantFull == (val > 0);
            }
            return any ? true : defaultBool;
        }

        private static string? GetArg(Dictionary<string, string>? args, string key)
            => args != null && args.TryGetValue(key, out string? v) ? v : null;

        private static bool HasBoolArg(Dictionary<string, string>? args, string key, out bool value)
        {
            value = false;
            if (args == null || !args.TryGetValue(key, out string? v)) return false;
            value = v.Equals("true", StringComparison.OrdinalIgnoreCase);
            return v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasDoubleArg(Dictionary<string, string>? args, string key, out double value)
        {
            value = 0.0;
            return args != null && args.TryGetValue(key, out string? v) &&
                   double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static double ParseDoubleArg(Dictionary<string, string>? args, string key, double fallback)
            => HasDoubleArg(args, key, out double v) ? v : fallback;

        private static int ParseIntArg(Dictionary<string, string>? args, string key, int fallback)
            => args != null && args.TryGetValue(key, out string? v) &&
               int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : fallback;
    }
}
