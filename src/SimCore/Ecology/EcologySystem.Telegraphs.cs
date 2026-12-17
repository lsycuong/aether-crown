using System;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    private void StepTelegraphs(SimWorld world, float dt)
    {
        if (ActiveTelegraphCount == 0) return;
        int alive = 0;
        Span<int> victims = stackalloc int[48];

        for (int i = 0; i < MaxTelegraphs; i++)
        {
            ref var tz = ref Telegraphs[i];
            if (tz.Active == 0) continue;
            tz.ElapsedSec += dt;
            if (tz.ElapsedSec >= tz.DurationSec)
            {
                ResolveTelegraphImpact(world, in tz, victims);
                tz.Active = 0;
                continue;
            }
            alive++;
        }
        ActiveTelegraphCount = alive;
    }

    private void ResolveTelegraphImpact(SimWorld world, in TelegraphZone tz, Span<int> victims)
    {
        UnitStore store = world.Store;
        float queryR = tz.Shape == TelegraphShape.Circle ? tz.RadiusPx : MathF.Max(tz.RadiusPx, tz.LengthPx);
        float qx = tz.Shape == TelegraphShape.Line ? tz.CenterX + MathF.Cos(tz.AngleRad) * (tz.LengthPx * 0.5f) : tz.CenterX;
        float qy = tz.Shape == TelegraphShape.Line ? tz.CenterY + MathF.Sin(tz.AngleRad) * (tz.LengthPx * 0.5f) : tz.CenterY;

        int n = world.SpatialGrid.QueryRadius(store, qx, qy, queryR + 40f, SpatialHashGrid.PlaneGround, victims);
        for (int k = 0; k < n; k++)
        {
            int v = victims[k];
            if ((store.Flags[v] & UnitFlags.Active) == 0 || store.TeamId[v] == tz.TeamId) continue;

            if (!IsPointInsideTelegraph(in tz, store.PosX[v], store.PosY[v])) continue;
            world.Combat.ApplySingleHitForTest(world, world.Registry!, v, tz.Damage, 1.2f, 1.2f, tz.TeamId, tz.SourceSlot);
            if ((store.Flags[v] & UnitFlags.Active) != 0 && tz.ApplyStatus != UnitStatusFlags.None)
                world.Combat.ApplyStatusEffect(world, v, tz.ApplyStatus, 4.0f, tz.SourceSlot);
            if (tz.MoraleDrain > 0f && store.CorpsId[v] < world.Commanders.Store.CorpsCount)
            {
                ref var c = ref world.Commanders.Store.Corps[store.CorpsId[v]];
                if (c.Active != 0) c.Morale = MathF.Max(0f, c.Morale - tz.MoraleDrain);
            }
        }

        if (tz.IceIntegrityDamage > 0f && world.CurrentMap != null)
            DamageBrittleIceInRadius(world, qx, qy, tz.RadiusPx, tz.IceIntegrityDamage);

        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, qx, qy, qx, qy, tz.RadiusPx * 0.8f, tz.TeamId, 0.55f, tz.ColorPacked));
    }

    public static bool IsPointInsideTelegraph(in TelegraphZone tz, float px, float py)
    {
        float dx = px - tz.CenterX;
        float dy = py - tz.CenterY;
        if (tz.Shape == TelegraphShape.Circle)
            return dx * dx + dy * dy <= tz.RadiusPx * tz.RadiusPx;

        float fx = MathF.Cos(tz.AngleRad);
        float fy = MathF.Sin(tz.AngleRad);
        float along = dx * fx + dy * fy;
        if (along < -10f || along > tz.LengthPx) return false;

        if (tz.Shape == TelegraphShape.Line)
        {
            float perp = MathF.Abs(-fy * dx + fx * dy);
            return perp <= tz.RadiusPx;
        }

        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist <= 8f) return true;
        float cosAng = along / dist;
        return cosAng >= MathF.Cos(tz.HalfAngleRad);
    }
}
