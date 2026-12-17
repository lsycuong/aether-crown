using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorBuffCooldownStore
{
    /// <summary>
    /// Exact O(1) 0-alloc aggregation matching <c>BuffSystem.GetModifiers</c> 1:1.
    /// </summary>
    public ActorBuffModifiers GetModifiers(int actorIndex)
    {
        if ((uint)actorIndex >= Capacity) return default;
        int count = ActiveBuffCount[actorIndex];
        if (count == 0) return default;

        int atkPct = 0, defPct = 0, armorRedPct = 0, dmgRedPct = 0;
        int reflectChance = 0, reflectDmg = 0, critPct = 0, dodgePct = 0;
        int maxHpPct = 0, maxMpPct = 0, curHpDmgPct = 0, maxMpDmgPct = 0;
        int trueFlat = 0, trueAtkPct = 0, armorPiercePct = 0, poisonCritPct = 0;
        int mpAbsorb = 0, mpToHp = 0, poisonArrowPct = 0, poisonArrowDur = 0;
        bool hasPoisonArrow = false, stunned = false, petrified = false, frozen = false;
        bool blinded = false, deepWound = false, electrified = false, poisoned = false;

        int baseIdx = actorIndex * MaxActiveBuffsPerActor;
        for (int i = 0; i < count; i++)
        {
            ref readonly ActorActiveBuff b = ref ActiveBuffs[baseIdx + i];
            switch (b.KindEnum)
            {
                case BuffKind.AttackUp: atkPct += b.Value; break;
                case BuffKind.DefenseUp: defPct += b.Value; break;
                case BuffKind.ArmorBreak: armorRedPct += b.Value; break;
                case BuffKind.DodgeUp: dodgePct += b.Value; break;
                case BuffKind.HpMpBoost:
                    maxHpPct += b.Value;
                    maxMpPct += b.SecondaryValue;
                    break;
                case BuffKind.CurrentHpDamage: curHpDmgPct += b.Value; break;
                case BuffKind.MaxMpDamagePassive: maxMpDmgPct += b.Value; break;
                case BuffKind.MaxHpRegenPassive: maxHpPct += b.Value; break;
                case BuffKind.ThornsReflect:
                    dmgRedPct += b.Value;
                    reflectChance = Math.Max(reflectChance, 25 + (b.Level - 1) * 5);
                    reflectDmg = Math.Max(reflectDmg, b.SecondaryValue);
                    break;
                case BuffKind.MpShield:
                    mpAbsorb = Math.Max(mpAbsorb, b.Value);
                    mpToHp = Math.Max(mpToHp, b.SecondaryValue);
                    break;
                case BuffKind.ArmorPiercePassive:
                    armorPiercePct += b.Value;
                    trueFlat += 10 + (b.Level - 1) * 2;
                    trueAtkPct += 2;
                    break;
                case BuffKind.PoisonCritPassive:
                    critPct += b.Value;
                    poisonCritPct += b.SecondaryValue;
                    break;
                case BuffKind.PoisonArrow:
                    hasPoisonArrow = true;
                    poisonArrowPct = Math.Max(poisonArrowPct, b.Value);
                    poisonArrowDur = Math.Max(poisonArrowDur, b.SecondaryValue);
                    break;
                case BuffKind.Stun: stunned = true; break;
                case BuffKind.Petrify: petrified = true; break;
                case BuffKind.Freeze: frozen = true; break;
                case BuffKind.Blind: blinded = true; break;
                case BuffKind.DeepWound: deepWound = true; break;
                case BuffKind.Electrified: electrified = true; break;
                case BuffKind.Poison: poisoned = true; break;
                case BuffKind.ClanBuff: break;
            }
        }

        return new ActorBuffModifiers(
            atkPct, defPct, armorRedPct, dmgRedPct,
            reflectChance, reflectDmg, critPct, dodgePct,
            maxHpPct, maxMpPct, curHpDmgPct, maxMpDmgPct,
            trueFlat, trueAtkPct, armorPiercePct, poisonCritPct,
            mpAbsorb, mpToHp, hasPoisonArrow, poisonArrowPct, poisonArrowDur,
            stunned, petrified, frozen, blinded, deepWound, electrified, poisoned);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetBuffedActorAt(int denseIndex) => _buffedActors[denseIndex];

    private void RemoveBuffedActorDense(int actorIndex)
    {
        int pos = _buffedActorDensePos[actorIndex];
        if (pos < 0) return;
        _buffedActorCount--;
        if (pos < _buffedActorCount)
        {
            int moved = _buffedActors[_buffedActorCount];
            _buffedActors[pos] = moved;
            _buffedActorDensePos[moved] = pos;
        }
        _buffedActorDensePos[actorIndex] = -1;
    }

    private void RemoveCooldownActorDense(int actorIndex)
    {
        int pos = _cooldownActorDensePos[actorIndex];
        if (pos < 0) return;
        _cooldownActorCount--;
        if (pos < _cooldownActorCount)
        {
            int moved = _cooldownActors[_cooldownActorCount];
            _cooldownActors[pos] = moved;
            _cooldownActorDensePos[moved] = pos;
        }
        _cooldownActorDensePos[actorIndex] = -1;
    }
}
