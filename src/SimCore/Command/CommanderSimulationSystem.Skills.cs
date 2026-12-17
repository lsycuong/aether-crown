using System;

namespace AetherCrown.SimCore.Command;

public sealed partial class CommanderSimulationSystem
{
    public bool TryCastSkill(SimWorld world, int cmdId, CommanderSkillSlot slot, float targetX, float targetY)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount) return false;
        ref var c = ref Store.Commanders[cmdId];
        if (c.Active == 0 || c.RoleMode is CommanderRoleMode.Wounded or CommanderRoleMode.OnStrike)
            return false;

        if (slot == CommanderSkillSlot.SkillE)
        {
            if (c.IsFieldOfficer != 0 || c.Level < 10) return false;
            if (c.SkillECdSec > 0f || c.Energy < 80f) return false;
            c.Energy -= 80f;
            c.SkillECdSec = 90f;
            c.SkillCastAnimTicks = 18;
            QueueSkillTelegraph(c.TeamId, (short)cmdId, c.Archetype, targetX, targetY, 1.5f);
            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, targetX, targetY, targetX, targetY, 110f, c.TeamId, 1.5f));
            return true;
        }

        if (slot == CommanderSkillSlot.SkillQ)
        {
            if (c.SkillQCdSec > 0f || c.Energy < 30f) return false;
            c.Energy -= 30f;
            c.SkillQCdSec = 18f;
            c.SkillCastAnimTicks = 15;
            ExecuteSkillQ(world, ref c);
            return true;
        }

        if (slot == CommanderSkillSlot.SkillW)
        {
            if (c.IsFieldOfficer != 0 && c.LearnedSkillW == OfficerSkillWId.None) return false;
            float cost = c.IsFieldOfficer != 0 ? AcademyCatalogs.GetSkillW(c.LearnedSkillW).EnergyCost : 45f;
            float cd = c.IsFieldOfficer != 0 ? AcademyCatalogs.GetSkillW(c.LearnedSkillW).CooldownSec : 24f;
            if (c.SkillWCdSec > 0f || c.Energy < cost) return false;
            c.Energy -= cost;
            c.SkillWCdSec = cd;
            c.SkillCastAnimTicks = 15;
            if (c.IsFieldOfficer != 0)
                ExecuteOfficerSkillW(world, ref c, targetX, targetY);
            else
                ExecuteSkillW(world, ref c, targetX, targetY);
            return true;
        }

        return false;
    }

    private void ExecuteSkillQ(SimWorld world, ref CommanderSlot c)
    {
        UnitStore store = world.Store;
        int myAlly = world.Economy.GetTeam(c.TeamId).Alliance;
        Span<int> hits = stackalloc int[64];
        int n = world.SpatialGrid.QueryRadius(store, c.PosX, c.PosY, 160f, SpatialHashGrid.PlaneGround, hits);

        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
            if (world.Economy.GetTeam(store.TeamId[s]).Alliance != myAlly) continue;

            if (c.Archetype == CommanderArchetype.Vaelen || c.Archetype == CommanderArchetype.FieldOfficer)
            {
                store.MaxShield[s] = MathF.Max(store.MaxShield[s], 160f);
                store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + 140f);
                store.ActiveBuffMask[s] |= 1;
            }
            else
            {
                float heal = c.Archetype == CommanderArchetype.Mira ? 140f : 110f;
                store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + heal);
                store.ActiveBuffMask[s] |= 2;
            }
        }

        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, c.PosX, c.PosY, c.PosX, c.PosY, 140f, c.TeamId, 0.55f));
        world.Combat.RecentSounds.Add(new SoundEvent("unit_ready", c.PosX, c.PosY));
    }

    private void ExecuteSkillW(SimWorld world, ref CommanderSlot c, float tx, float ty)
    {
        UnitStore store = world.Store;
        int myAlly = world.Economy.GetTeam(c.TeamId).Alliance;
        float cx = c.Archetype == CommanderArchetype.Vaelen ? c.PosX : tx;
        float cy = c.Archetype == CommanderArchetype.Vaelen ? c.PosY : ty;
        float dmg = c.Archetype switch
        {
            CommanderArchetype.Lyra => 150f,
            CommanderArchetype.Mira => 135f,
            _ => 120f
        };

        Span<int> hits = stackalloc int[64];
        int n = world.SpatialGrid.QueryRadius(store, cx, cy, 130f, SpatialHashGrid.PlaneGround, hits);
        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
            if (world.Economy.GetTeam(store.TeamId[s]).Alliance == myAlly) continue;

            ApplyCommanderDamage(world, s, dmg, c.TeamId, c.UnitSlot);

            // Concussive slow / shield drain
            store.CurrentThrottle[s] *= 0.4f;
        }

        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, cx, cy, cx, cy, 90f, c.TeamId, 0.45f));
        world.Combat.RecentSounds.Add(new SoundEvent("missile_hit", cx, cy));
    }

    private void ExecuteOfficerSkillW(SimWorld world, ref CommanderSlot c, float tx, float ty)
    {
        UnitStore store = world.Store;
        int myAlly = world.Economy.GetTeam(c.TeamId).Alliance;
        ref readonly var sk = ref AcademyCatalogs.GetSkillW(c.LearnedSkillW);
        Span<int> hits = stackalloc int[48];
        int n = world.SpatialGrid.QueryRadius(store, tx, ty, sk.RadiusPx, SpatialHashGrid.PlaneGround, hits);

        switch (c.LearnedSkillW)
        {
            case OfficerSkillWId.SKW_01_SyncShieldWall:
            {
                int boosted = 0;
                for (int i = 0; i < n && boosted < 6; i++)
                {
                    int s = hits[i];
                    if ((store.Flags[s] & UnitFlags.Dead) != 0 || world.Economy.GetTeam(store.TeamId[s]).Alliance != myAlly) continue;
                    store.MaxShield[s] = MathF.Max(store.MaxShield[s], 180f);
                    store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + 180f);
                    boosted++;
                }
                break;
            }
            case OfficerSkillWId.SKW_02_ReconFlare:
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShieldHit, tx, ty, tx, ty, sk.RadiusPx, c.TeamId, 1.0f));
                break;
            case OfficerSkillWId.SKW_03_ConcussionSnare:
                for (int i = 0; i < n; i++)
                {
                    int s = hits[i];
                    if ((store.Flags[s] & UnitFlags.Dead) != 0 || world.Economy.GetTeam(store.TeamId[s]).Alliance == myAlly) continue;
                    store.CurrentThrottle[s] *= 0.60f;
                }
                break;
            case OfficerSkillWId.SKW_04_EmergencyRationsCrate:
            {
                int healed = 0;
                for (int i = 0; i < n && healed < 8; i++)
                {
                    int s = hits[i];
                    if ((store.Flags[s] & UnitFlags.Dead) != 0 || world.Economy.GetTeam(store.TeamId[s]).Alliance != myAlly) continue;
                    store.Hp[s] = MathF.Min(store.MaxHp[s], store.Hp[s] + store.MaxHp[s] * 0.10f);
                    healed++;
                }
                break;
            }
            case OfficerSkillWId.SKW_05_MiniAegisDispel:
                for (int i = 0; i < n; i++)
                {
                    int s = hits[i];
                    if ((store.Flags[s] & UnitFlags.Dead) != 0 || world.Economy.GetTeam(store.TeamId[s]).Alliance == myAlly) continue;
                    store.Shield[s] *= 0.50f;
                }
                break;
            case OfficerSkillWId.SKW_06_OrderedWithdrawOrder:
                if (c.CorpsId >= 0 && c.CorpsId < Store.CorpsCount)
                    Store.Corps[c.CorpsId].RetreatTimerSec = MathF.Max(Store.Corps[c.CorpsId].RetreatTimerSec, 5f);
                break;
        }
        world.Combat.RecentSounds.Add(new SoundEvent("academy_quill_seal", tx, ty));
    }

    private void QueueSkillTelegraph(byte teamId, short cmdId, CommanderArchetype arch, float x, float y, float delaySec)
    {
        for (int i = 0; i < MaxPendingTelegraphs; i++)
        {
            if (_telegraphs[i].Active != 0) continue;
            _telegraphs[i] = new PendingSkillTelegraph
            {
                Active = 1,
                TeamId = teamId,
                CommanderId = cmdId,
                Archetype = arch,
                TargetX = x,
                TargetY = y,
                DelayLeftSec = delaySec
            };
            return;
        }
    }

    private void StepPendingTelegraphs(SimWorld world, float dt)
    {
        UnitStore store = world.Store;
        Span<int> hits = stackalloc int[64];
        for (int i = 0; i < MaxPendingTelegraphs; i++)
        {
            if (_telegraphs[i].Active == 0) continue;
            _telegraphs[i].DelayLeftSec -= dt;
            if (_telegraphs[i].DelayLeftSec > 0f) continue;

            var tg = _telegraphs[i];
            _telegraphs[i].Active = 0;
            int myAlly = world.Economy.GetTeam(tg.TeamId).Alliance;
            int cmdUnit = (tg.CommanderId >= 0 && tg.CommanderId < Store.CommanderCount)
                ? Store.Commanders[tg.CommanderId].UnitSlot : -1;

            int n = world.SpatialGrid.QueryRadius(store, tg.TargetX, tg.TargetY, 175f, SpatialHashGrid.PlaneGround, hits);
            for (int k = 0; k < n; k++)
            {
                int s = hits[k];
                if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
                int sAlly = world.Economy.GetTeam(store.TeamId[s]).Alliance;
                if (sAlly != myAlly)
                {
                    ApplyCommanderDamage(world, s, 360f, tg.TeamId, cmdUnit);
                }
                else
                {
                    store.MaxShield[s] = MathF.Max(store.MaxShield[s], 120f);
                    store.Shield[s] = MathF.Min(store.MaxShield[s], store.Shield[s] + 120f);
                }
            }

            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, tg.TargetX, tg.TargetY, tg.TargetX, tg.TargetY, 175f, tg.TeamId, 0.75f));
            world.Combat.RecentSounds.Add(new SoundEvent("unit_explode", tg.TargetX, tg.TargetY));
        }
    }

    /// <summary>
    /// Hyperbolic Soft-Cap from PHASE_03 §2.2:
    /// EffectiveBonus(raw, cap) = cap * (raw / (raw + cap * 0.65)) when raw &gt; cap * 0.5.
    /// </summary>
    public static float ComputeSoftCappedBonus(float raw, float cap)
    {
        if (raw <= 0f || cap <= 0f) return 0f;
        if (raw <= cap * 0.5f) return raw;
        return cap * (raw / (raw + cap * 0.65f));
    }

    private void StepCommanderAuras(SimWorld world, long tick)
    {
        UnitStore store = world.Store;
        Span<int> nearby = stackalloc int[128];

        // Clear transient BuffTierPacked on active units before deterministic Non-Stacking Aura pass
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            store.BuffTierPacked[s] = 0;
        }

        // Non-Stacking Aura broadcast (ascending cmdId = 100% deterministic)
        for (int cmdId = 0; cmdId < Store.CommanderCount; cmdId++)
        {
            ref readonly var c = ref Store.Commanders[cmdId];
            if (c.Active == 0 || c.RoleMode is CommanderRoleMode.Wounded or CommanderRoleMode.OnStrike or CommanderRoleMode.Expedition)
                continue;

            int myAlly = world.Economy.GetTeam(c.TeamId).Alliance;
            float auraRad = 320f + Math.Min(4, (int)c.StarRank) * 24f;
            int count = world.SpatialGrid.QueryRadius(store, c.PosX, c.PosY, auraRad, SpatialHashGrid.PlaneGround, nearby);

            float cmdRawOff = 0.14f + c.Level * 0.01f;
            float cmdRawDef = 0.12f + c.Level * 0.008f;
            if (Store.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander] != 0) cmdRawOff += 0.08f;
            if (Store.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander + 1] != 0) cmdRawDef += 0.08f;

            float effOff = ComputeSoftCappedBonus(cmdRawOff, 0.45f);
            float effDef = ComputeSoftCappedBonus(cmdRawDef, 0.30f);
            byte offTier = (byte)Math.Clamp((int)MathF.Round((effOff / 0.45f) * 15f), 0, 15);
            byte defTier = (byte)Math.Clamp((int)MathF.Round((effDef / 0.30f) * 15f), 0, 15);

            for (int k = 0; k < count; k++)
            {
                int s = nearby[k];
                if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
                if (world.Economy.GetTeam(store.TeamId[s]).Alliance != myAlly) continue;

                // Non-stacking: take Max per channel
                byte cur = store.BuffTierPacked[s];
                byte curOff = (byte)((cur >> 4) & 0xF);
                byte curDef = (byte)(cur & 0xF);
                byte bestOff = Math.Max(curOff, offTier);
                byte bestDef = Math.Max(curDef, defTier);
                store.BuffTierPacked[s] = (byte)((bestOff << 4) | bestDef);
                store.ActiveBuffMask[s] |= 4;
            }
        }
        _ = tick;
    }
}
