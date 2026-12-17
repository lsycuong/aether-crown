using System;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.Net;

public sealed partial class AcReplayLog
{
    public static ulong ComputeStateChecksum(SimWorld world)
    {
        unchecked
        {
            const ulong prime = 1099511628211UL;
            ulong hash = 14695981039346656037UL;
            hash = (hash ^ (ulong)world.TickNumber) * prime;
            hash = (hash ^ (ulong)world.MatchSeed) * prime;
            hash = (hash ^ (ulong)world.WeatherOverrideTypeId) * prime;
            hash = (hash ^ (ulong)(world.CurrentMap?.DefaultWeatherTypeId ?? 0)) * prime;
            hash = (hash ^ (ulong)world.Store.ActiveCount) * prime;
            hash = (hash ^ (ulong)world.Combat.Projectiles.ActiveCount) * prime;

            UnitStore st = world.Store;
            for (int i = 0; i < st.ActiveCount; i++)
            {
                int s = st.ActiveIndices[i];
                hash = (hash ^ (ulong)st.TypeId[s]) * prime;
                hash = (hash ^ (ulong)st.TeamId[s]) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(st.PosX[s])) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(st.PosY[s])) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(st.Hp[s])) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(st.Shield[s])) * prime;
                hash = (hash ^ (ulong)st.Order[s]) * prime;
                hash = (hash ^ (ulong)st.StatusMask[s]) * prime;
                hash = (hash ^ (ulong)st.VeterancyRank[s]) * prime;
                hash = (hash ^ (ulong)st.ArenaId[s]) * prime;

                ref readonly ActorProfileData ap = ref world.Actors.UnitProfiles[s];
                hash = (hash ^ ap.Enabled) * prime;
                if (ap.Enabled != 0)
                {
                    hash = MixActorProfile(hash, prime, in ap);
                    ref readonly ActorMotionState am = ref world.ActorMotions.UnitMotions[s];
                    hash = MixActorMotion(hash, prime, in am);
                }
            }

            for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = world.Economy.GetTeam(t);
                hash = (hash ^ (ulong)(long)Math.Round(ts.Credits)) * prime;
                hash = (hash ^ (ts.Defeated ? 1UL : 0UL)) * prime;
                hash = (hash ^ (ulong)world.Empire.GetTeamEra(t)) * prime;
                hash = (hash ^ (ulong)world.Empire.ErasAndFaith[t].Faith) * prime;
            }

            var ss = world.Colony.Settlements;
            hash = (hash ^ (ulong)ss.SettlementCount) * prime;
            for (int i = 0; i < ss.SettlementCount; i++)
            {
                if (!ss.Active[i]) continue;
                hash = (hash ^ (ulong)ss.OwnerTeam[i]) * prime;
                hash = (hash ^ (ulong)ss.Tier[i]) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ss.StockRations[i])) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ss.StockAlloy[i])) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ss.StockFuel[i])) * prime;
                hash = (hash ^ (ulong)ss.Cohorts[i].TotalPopulation) * prime;
            }
            for (int i = 0; i < world.Colony.VisualCitizenCount; i++)
            {
                ref readonly var cz = ref world.Colony.Citizens[i];
                if (cz.Alive == 0) continue;
                hash = (hash ^ (ulong)(byte)cz.State) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(cz.PosX)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(cz.PosY)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(cz.Hunger)) * prime;
                hash = MixActorProfile(hash, prime, in cz.Profile);
                hash = MixActorMotion(hash, prime, in world.Colony.Motions.CitizenMotions[i]);
            }

            hash = MixWorldEcology(hash, prime, world);
            hash = MixSkillCombat(hash, prime, world);

            var cs = world.Commanders.Store;
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                ref readonly var c = ref cs.Commanders[i];
                if (c.Active == 0) continue;
                hash = (hash ^ (ulong)(byte)c.RoleMode) * prime;
                hash = (hash ^ (ulong)c.Level) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(c.Xp)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(c.Energy)) * prime;
            }

            for (int i = 0; i < world.Empire.Incubators.Length; i++)
            {
                if (world.Empire.Incubators[i].Active == 0) continue;
                hash = (hash ^ (ulong)world.Empire.Incubators[i].ProgressTicks) * prime;
                hash = (hash ^ (ulong)world.Empire.Incubators[i].SpeciesId) * prime;
            }
            for (int i = 0; i < world.Empire.TamedBeasts.Length; i++)
            {
                if (world.Empire.TamedBeasts[i].Active == 0) continue;
                hash = (hash ^ (ulong)(byte)world.Empire.TamedBeasts[i].Role) * prime;
                hash = (hash ^ (ulong)world.Empire.TamedBeasts[i].Bond) * prime;
            }

            hash = (hash ^ (world.Dungeons.IsOverworldStasisActive ? 1UL : 0UL)) * prime;
            for (int a = 0; a < SimCore.Dungeons.DungeonCatalogs.MaxArenaSlots; a++)
            {
                if (world.Dungeons.Arenas[a].Active == 0) continue;
                hash = (hash ^ (ulong)world.Dungeons.Arenas[a].CurrentFloor) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(world.Dungeons.Arenas[a].AlertScore)) * prime;
                hash = (hash ^ (ulong)world.Dungeons.Arenas[a].CollapseTicksLeft) * prime;
            }

            hash = (hash ^ (ulong)world.Naval.CurrentTide) * prime;
            hash = (hash ^ (ulong)world.Naval.TideTicksLeft) * prime;
            hash = (hash ^ (ulong)(byte)world.Ecology.Season.CurrentSeason) * prime;
            hash = (hash ^ (ulong)(int)MathF.Round(world.Ecology.Season.WinterSnowFactor * 100f)) * prime;
            hash = (hash ^ (ulong)world.Titans.TotalRailsLaid) * prime;
            for (int i = 0; i < world.Titans.TitanCount; i++)
            {
                if (world.Titans.Titans[i].Active == 0) continue;
                hash = (hash ^ (ulong)(byte)world.Titans.Titans[i].DeployState) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(world.Titans.Titans[i].StoredFuel)) * prime;
            }
            for (int i = 0; i < SimCore.Terraforming.TerraformingSystem.MaxCataclysms; i++)
            {
                if (world.Terraforming.Cataclysms[i].Active == 0) continue;
                hash = (hash ^ (ulong)(byte)world.Terraforming.Cataclysms[i].Kind) * prime;
                hash = (hash ^ (ulong)world.Terraforming.Cataclysms[i].ActiveTicksLeft) * prime;
            }
            for (int i = 0; i < SimCore.Command.AcademyAndExpeditionSystem.MaxExpeditions; i++)
            {
                ref readonly var ex = ref world.Academy.Expeditions[i];
                if (ex.State == SimCore.Command.ExpeditionState.Empty) continue;
                hash = (hash ^ (ulong)(byte)ex.State) * prime;
                hash = (hash ^ (ulong)ex.RemainingTicks) * prime;
            }
            hash = (hash ^ (ulong)world.Clock.DayNumber) * prime;
            hash = (hash ^ (ulong)(int)MathF.Round(world.Clock.NormalizedTime * 10000f)) * prime;
            return hash;
        }
    }

    private static ulong MixActorProfile(ulong hash, ulong prime, in ActorProfileData p)
    {
        unchecked
        {
            hash = (hash ^ p.ClassId) * prime;
            hash = (hash ^ p.Gender) * prime;
            hash = (hash ^ p.Level) * prime;
            hash = (hash ^ p.Exp) * prime;
            hash = (hash ^ (ulong)(uint)p.MountKind) * prime;
            hash = (hash ^ (ulong)(uint)(int)p.MountIndex) * prime;
            hash = (hash ^ (ulong)(uint)(int)p.PetIndex) * prime;
            hash = (hash ^ p.EnhanceLevel) * prime;
            hash = (hash ^ p.ClanSkillId) * prime;
            hash = (hash ^ p.ClanSkillLv) * prime;
            hash = (hash ^ (ulong)(uint)p.CurrentMp) * prime;
            hash = (hash ^ p.Strength) * prime;
            hash = (hash ^ p.Agility) * prime;
            hash = (hash ^ p.Spirit) * prime;
            hash = (hash ^ p.Health) * prime;
            hash = (hash ^ p.Luck) * prime;
            hash = (hash ^ p.PackedCareerLevels) * prime;
            for (int k = 0; k < ActorProfileData.MaxClassSkillSlots; k++)
                hash = (hash ^ p.GetSkillLevel(k)) * prime;
            return hash;
        }
    }

    private static ulong MixActorMotion(ulong hash, ulong prime, in ActorMotionState m)
    {
        unchecked
        {
            hash = (hash ^ m.AnimState) * prime;
            hash = (hash ^ m.Direction) * prime;
            hash = (hash ^ m.CharFrame) * prime;
            hash = (hash ^ m.MountFrameIndex) * prime;
            hash = (hash ^ (ulong)(int)MathF.Round(m.JumpZ * 100f)) * prime;
            hash = (hash ^ (ulong)(int)MathF.Round(m.PetX)) * prime;
            hash = (hash ^ (ulong)(int)MathF.Round(m.PetY)) * prime;
            return hash;
        }
    }

    private static ulong MixWorldEcology(ulong hash, ulong prime, SimWorld world)
    {
        unchecked
        {
            var eco = world.WorldEcology;
            var ms = eco.Monsters;
            hash = (hash ^ (ulong)ms.ActiveCount) * prime;
            hash = (hash ^ (ulong)ms.AliveCount) * prime;
            hash = (hash ^ (ulong)eco.MonsterKillsTotal) * prime;
            hash = (hash ^ (ulong)eco.BossKillsTotal) * prime;
            hash = (hash ^ (ulong)eco.Npcs.ActiveCount) * prime;
            for (int i = 0; i < ms.ActiveCount; i++)
            {
                int s = ms.ActiveSlots[i];
                hash = (hash ^ (ulong)(ushort)ms.TemplateId[s]) * prime;
                hash = (hash ^ ms.Level[s]) * prime;
                hash = (hash ^ (ulong)(byte)ms.State[s]) * prime;
                hash = (hash ^ (ulong)(long)Math.Round(ms.Hp[s] * 10.0)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ms.PosX[s] * 10f)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ms.PosY[s] * 10f)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ms.KnockZ[s] * 100f)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(ms.RespawnTimerSec[s] * 100f)) * prime;
            }
            return hash;
        }
    }

    private static ulong MixSkillCombat(ulong hash, ulong prime, SimWorld world)
    {
        unchecked
        {
            ActorSkillCombatSystem? sc = world.SkillCombatOrNull;
            if (sc == null) return hash;
            hash = (hash ^ (ulong)sc.TotalSkillsCast) * prime;
            hash = (hash ^ (ulong)sc.TotalHitsApplied) * prime;
            hash = (hash ^ (ulong)sc.Buffs.BuffedActorCount) * prime;
            hash = (hash ^ (ulong)sc.Buffs.CooldownActorCount) * prime;
            hash = (hash ^ (ulong)sc.Projectiles.ActiveProjectileCount) * prime;
            hash = (hash ^ (ulong)sc.Projectiles.ActiveBeamCount) * prime;
            for (int i = 0; i < sc.Projectiles.ActiveProjectileCount; i++)
            {
                ref readonly var p = ref sc.Projectiles.Projectiles[i];
                hash = (hash ^ (ulong)(int)MathF.Round(p.X * 10f)) * prime;
                hash = (hash ^ (ulong)(int)MathF.Round(p.Y * 10f)) * prime;
            }
            return hash;
        }
    }
}
