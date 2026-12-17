using System.Collections.Generic;

namespace AetherCrown.Units;

/// <summary>
/// Evaluates active dynamic triggers and action definitions for a custom unit at runtime.
/// </summary>
public static class RwActionEvaluator
{
    public static List<ActionDef> EvaluateAutoTriggers(RwUnitDef def, in LogicEvalContext ctx)
    {
        var fired = new List<ActionDef>();
        EvaluateAutoTriggers(def, in ctx, fired);
        return fired;
    }

    public static void EvaluateAutoTriggers(RwUnitDef def, in LogicEvalContext ctx, List<ActionDef> dst)
    {
        dst.Clear();
        for (int i = 0; i < def.Actions.Count; i++)
        {
            ActionDef act = def.Actions[i];
            if (act.AutoTrigger == null) continue;
            if (!act.AutoTrigger.Evaluate(in ctx)) continue;

            if (act.IsActive != null && !act.IsActive.Evaluate(in ctx)) continue;
            dst.Add(act);
        }
    }
}
