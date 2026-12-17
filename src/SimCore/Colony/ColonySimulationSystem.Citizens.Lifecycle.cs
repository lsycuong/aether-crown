using System;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private void TryPairCourtshipCouples(long tick)
    {
        for (int sid = 0; sid < Settlements.SettlementCount; sid++)
        {
            if (!Settlements.Active[sid]) continue;
            ref readonly var coh = ref Settlements.Cohorts[sid];
            if (coh.TotalPopulation >= coh.PopCap) continue;

            int bushIdx = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.FlowerBush, Settlements.PosX[sid], Settlements.PosY[sid], requireFreeSlot: false, requireNonDepleted: true);
            int tentIdx = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.Tent, Settlements.PosX[sid], Settlements.PosY[sid], requireFreeSlot: false, requireNonDepleted: false);
            if (bushIdx < 0 || tentIdx < 0) continue;

            int femaleIdx = -1;
            int maleIdx = -1;
            for (int i = 0; i < VisualCitizenCount; i++)
            {
                ref readonly var c = ref Citizens[i];
                if (c.Alive == 0 || c.HomeSettlementId != sid || c.ManualLocked != 0) continue;
                if (c.State is not (CitizenState.Idle or CitizenState.Work or CitizenState.FarmResource)) continue;
                if (c.Hunger >= 60f || c.Mood < 45f || c.DiseaseId != CitizenDisease.None || c.CourtshipCdSec > 0f) continue;
                if (c.AgeYears < 14 || c.AgeYears > 50) continue;

                if (femaleIdx < 0 && c.Gender == CitizenGender.Female && c.AgeYears <= 45 && c.Mood >= 50f)
                    femaleIdx = i;
                else if (maleIdx < 0 && c.Gender == CitizenGender.Male)
                    maleIdx = i;

                if (femaleIdx >= 0 && maleIdx >= 0) break;
            }

            if (femaleIdx < 0 || maleIdx < 0) continue;

            ref var f = ref Citizens[femaleIdx];
            ref var m = ref Citizens[maleIdx];
            f.PartnerCitizenIdx = (short)maleIdx;
            f.TargetBuildingIdx = (short)tentIdx;
            Settlements.GetBuildingInteractionPoint(tentIdx, 3, out f.TargetX, out f.TargetY);
            f.State = CitizenState.Move;
            f.BubbleIcon = CitizenBubble.Flower;

            m.PartnerCitizenIdx = (short)femaleIdx;
            m.TargetBuildingIdx = (short)bushIdx;
            m.TargetX = Settlements.Buildings[bushIdx].PosX;
            m.TargetY = Settlements.Buildings[bushIdx].PosY;
            m.State = CitizenState.PickFlower;
            m.BubbleIcon = CitizenBubble.Flower;
            _ = tick;
        }
    }

    private void HandleCitizenNaturalDeath(ref VisualCitizenSlot u, int sid)
    {
        u.Alive = 0;
        VisualDeathCount++;
        ref var c = ref Settlements.Cohorts[sid];
        if (c.TombstoneCount < 5)
            c.TombstoneCount++;
        PushDispatch(PendingColonyDispatchKind.ElderRetired, (short)sid, Settlements.PosX[sid], Settlements.PosY[sid]);
        SyncCohortStatsForSettlement(sid);
    }

    private void StepDistantCohort(int sid, long tick, float dtSec)
    {
        ref var c = ref Settlements.Cohorts[sid];
        int visualPop = 0;
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            if (Citizens[i].Alive != 0 && Citizens[i].HomeSettlementId == sid)
            {
                visualPop = 1;
                break;
            }
        }
        if (visualPop > 0) return;

        int freeSlots = Math.Max(0, c.PopCap - c.TotalPopulation);
        int pairs = Math.Min(c.MaleAdults, c.FemaleAdults);
        if (freeSlots > 0 && pairs > 0 && Settlements.StockRations[sid] > 20f && c.AvgMood >= 50)
        {
            float seasonMult = CurrentSeason switch
            {
                SeasonKind.Spring => 1.25f,
                SeasonKind.Winter => 0.65f,
                _ => 1.0f
            };
            float festMult = Settlements.FestivalTimerSec[sid] > 0f ? 1.50f : 1.0f;
            float birthProb = Math.Clamp(Math.Min(freeSlots, pairs) * 0.025f * (0.8f + c.AvgMood / 250f) * seasonMult * festMult, 0f, 0.35f);
            c.BirthAccum += birthProb;
            if (c.BirthAccum >= 1.0f)
            {
                c.BirthAccum -= 1.0f;
                c.ChildrenCount++;
            }
        }
        _ = tick;
        _ = dtSec;
    }

    private void SyncAllCohortStatsSinglePass()
    {
        int sc = Settlements.SettlementCount;
        if (sc <= 0) return;
        Array.Clear(_cohortTmpKids, 0, sc);
        Array.Clear(_cohortTmpAdults, 0, sc);
        Array.Clear(_cohortTmpElders, 0, sc);
        Array.Clear(_cohortTmpMales, 0, sc);
        Array.Clear(_cohortTmpFemales, 0, sc);
        Array.Clear(_cohortTmpSick, 0, sc);
        Array.Clear(_cohortTmpStrikes, 0, sc);
        Array.Clear(_cohortTmpCount, 0, sc);
        Array.Clear(_cohortTmpH, 0, sc);
        Array.Clear(_cohortTmpM, 0, sc);
        Array.Clear(_cohortTmpF, 0, sc);

        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0) continue;
            int sid = u.HomeSettlementId;
            if ((uint)sid >= (uint)sc || !Settlements.Active[sid]) continue;
            _cohortTmpCount[sid]++;
            _cohortTmpH[sid] += u.Hunger;
            _cohortTmpM[sid] += u.Mood;
            _cohortTmpF[sid] += u.Fatigue;
            if (u.DiseaseId != CitizenDisease.None) _cohortTmpSick[sid]++;
            if (u.State == CitizenState.Strike) _cohortTmpStrikes[sid]++;
            if (u.AgeGroup == CitizenAgeGroup.Child) _cohortTmpKids[sid]++;
            else if (u.AgeGroup == CitizenAgeGroup.Elder) _cohortTmpElders[sid]++;
            else
            {
                _cohortTmpAdults[sid]++;
                if (u.Gender == CitizenGender.Male) _cohortTmpMales[sid]++;
                else _cohortTmpFemales[sid]++;
            }
        }

        for (int sid = 0; sid < sc; sid++)
        {
            int n = _cohortTmpCount[sid];
            if (n == 0 || !Settlements.Active[sid]) continue;
            ref var c = ref Settlements.Cohorts[sid];
            c.ChildrenCount = _cohortTmpKids[sid];
            c.AdultsCount = _cohortTmpAdults[sid];
            c.EldersCount = _cohortTmpElders[sid];
            c.MaleAdults = _cohortTmpMales[sid];
            c.FemaleAdults = _cohortTmpFemales[sid];
            c.SickCount = _cohortTmpSick[sid];
            c.StrikeCount = _cohortTmpStrikes[sid];
            float invN = 1f / n;
            c.AvgHunger = (byte)Math.Clamp(_cohortTmpH[sid] * invN, 0f, 100f);
            c.AvgMood = (byte)Math.Clamp(_cohortTmpM[sid] * invN, 0f, 100f);
            c.AvgFatigue = (byte)Math.Clamp(_cohortTmpF[sid] * invN, 0f, 100f);
        }
    }

    public void SyncCohortStatsForSettlement(int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return;
        ushort kids = 0, adults = 0, elders = 0, males = 0, females = 0, sick = 0, strikes = 0;
        float sumH = 0f, sumM = 0f, sumF = 0f;
        int n = 0;
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0 || u.HomeSettlementId != sid) continue;
            n++;
            sumH += u.Hunger;
            sumM += u.Mood;
            sumF += u.Fatigue;
            if (u.DiseaseId != CitizenDisease.None) sick++;
            if (u.State == CitizenState.Strike) strikes++;
            if (u.AgeGroup == CitizenAgeGroup.Child) kids++;
            else if (u.AgeGroup == CitizenAgeGroup.Elder) elders++;
            else
            {
                adults++;
                if (u.Gender == CitizenGender.Male) males++;
                else females++;
            }
        }
        if (n == 0) return;

        ref var c = ref Settlements.Cohorts[sid];
        c.ChildrenCount = kids;
        c.AdultsCount = adults;
        c.EldersCount = elders;
        c.MaleAdults = males;
        c.FemaleAdults = females;
        c.SickCount = sick;
        c.StrikeCount = strikes;
        c.AvgHunger = (byte)Math.Clamp(sumH / n, 0f, 100f);
        c.AvgMood = (byte)Math.Clamp(sumM / n, 0f, 100f);
        c.AvgFatigue = (byte)Math.Clamp(sumF / n, 0f, 100f);
    }

    internal void RebuildCitizenSpatialHash()
    {
        int count = VisualCitizenCount;
        short[] head = Motions.CitizenGridHead;
        short[] next = Motions.CitizenGridNext;
        Array.Fill(head, (short)-1);
        if (count <= 0) return;

        const float invCell = 1f / 64f;
        for (int i = 0; i < count; i++)
        {
            ref readonly var c = ref Citizens[i];
            if (c.Alive == 0 || c.State == CitizenState.TentHeart)
            {
                next[i] = -1;
                continue;
            }
            int cx = (int)MathF.Floor(c.PosX * invCell);
            int cy = (int)MathF.Floor(c.PosY * invCell);
            int bucket = ((cx * 73856093) ^ (cy * 19349663)) & (ActorMotionStore.CitizenGridBuckets - 1);
            next[i] = head[bucket];
            head[bucket] = (short)i;
        }
    }

    private void ResolveCitizenPersonalSpace(SimWorld world, float dt)
    {
        if ((world.TickNumber & 1) != 0) return;
        int count = VisualCitizenCount;
        if (count <= 0) return;

        RebuildCitizenSpatialHash();
        short[] head = Motions.CitizenGridHead;
        short[] next = Motions.CitizenGridNext;
        float stepCap = MathF.Min(1.6f, MathF.Max(0.35f, dt * 18f));
        Span<int> unitHits = stackalloc int[12];
        bool hasMobileUnits = world.Store.ActiveCount > world.Store.ActiveBuildingCount &&
            world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells;
        const float invCell = 1f / 64f;

        for (int i = 0; i < count; i++)
        {
            ref var a = ref Citizens[i];
            if (a.Alive == 0 || a.State != CitizenState.Idle) continue;
            bool aChild = a.AgeGroup == CitizenAgeGroup.Child;
            float pushX = 0f, pushY = 0f;

            int minCx = (int)MathF.Floor((a.PosX - 18f) * invCell);
            int maxCx = (int)MathF.Floor((a.PosX + 18f) * invCell);
            int minCy = (int)MathF.Floor((a.PosY - 14f) * invCell);
            int maxCy = (int)MathF.Floor((a.PosY + 14f) * invCell);
            for (int cy = minCy; cy <= maxCy; cy++)
            {
                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    int bucket = ((cx * 73856093) ^ (cy * 19349663)) & (ActorMotionStore.CitizenGridBuckets - 1);
                    for (short j = head[bucket]; j >= 0; j = next[j])
                    {
                        if (j <= i) continue;
                        ref var b = ref Citizens[j];
                        if (b.Alive == 0 || b.State != CitizenState.Idle) continue;
                        float rx = (aChild && b.AgeGroup == CitizenAgeGroup.Child) ? 14f : 18f;
                        float ry = (aChild && b.AgeGroup == CitizenAgeGroup.Child) ? 11f : 14f;
                        float dx = a.PosX - b.PosX;
                        float dy = a.PosY - b.PosY;
                        if (MathF.Abs(dx) >= rx || MathF.Abs(dy) >= ry) continue;

                        float nx = dx / rx, ny = dy / ry;
                        float e2 = nx * nx + ny * ny;
                        if (e2 >= 1f) continue;

                        float d = MathF.Sqrt(MathF.Max(0.0001f, e2));
                        float pen = (1f - d) * stepCap * 14f;
                        float inv = 1f / d;
                        float px = nx * inv * pen;
                        float py = ny * inv * pen;
                        if (MathF.Abs(dx) < 4.5f) px += (((i ^ j) & 1) == 0 ? 1f : -1f) * pen * 0.55f;
                        pushX += px * 0.5f; pushY += py * 0.5f;
                        b.PosX -= px * 0.5f; b.PosY -= py * 0.5f;
                    }
                }
            }

            if (hasMobileUnits)
            {
                int n = world.SpatialGrid.QueryRadius(world.Store, a.PosX, a.PosY, 34f, SpatialHashGrid.PlaneGround, unitHits);
                for (int k = 0; k < n; k++)
                {
                    int us = unitHits[k];
                    UnitFlags uf = world.Store.Flags[us];
                    if ((uf & (UnitFlags.Building | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != 0) continue;
                    float rx = MathF.Max(18f, world.Store.Radius[us] + CitizenCollisionRadius + 2f);
                    float ry = rx * 0.78f;
                    float dx = a.PosX - world.Store.PosX[us];
                    float dy = a.PosY - world.Store.PosY[us];
                    float nx = dx / rx, ny = dy / ry;
                    float e2 = nx * nx + ny * ny;
                    if (e2 >= 1f) continue;
                    float d = MathF.Sqrt(MathF.Max(0.0001f, e2));
                    float pen = (1f - d) * stepCap * 18f;
                    pushX += (nx / d) * pen;
                    pushY += (ny / d) * pen;
                }
            }

            if (pushX != 0f || pushY != 0f)
            {
                a.PosX += pushX;
                a.PosY += pushY;
                ClampPointOutsideObstaclesFast(world, ref a.PosX, ref a.PosY, CitizenCollisionRadius);
            }
        }
    }
}
