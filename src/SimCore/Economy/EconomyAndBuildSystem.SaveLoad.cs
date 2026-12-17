using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public UnitHandle SpawnSlotForRestore(
        SimWorld world,
        RwUnitDef? def,
        float px,
        float py,
        int teamId,
        MovementType move,
        ushort typeId)
    {
        UnitHandle h = world.Store.Spawn(px, py, teamId, move, typeId: typeId);
        if (h.IsValid && def != null)
        {
            world.Store.ApplyMovementDef(h.Index, def);
            if (def.Core.IsBuilding)
                ApplyBuildingFootprint(world, px, py, def, blocked: true);
        }
        return h;
    }

    public void ExportTeamAndCustomState(
        BinaryWriter bw,
        SimWorld world,
        IReadOnlyList<int> savedSlots,
        IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(TeamUnitCap);
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamState ts = _teams[t];
            bw.Write(ts.Alliance);
            bw.Write(ts.Credits);
            bw.Write(ts.UnitCount);
            bw.Write(ts.Defeated);
            bw.Write(ts.UnitsCreated);
            bw.Write(ts.BuildingsBuilt);
            bw.Write(ts.UnitsLost);
            bw.Write(ts.BuildingsLost);
            bw.Write(ts.UnitsKilled);
            bw.Write(ts.BuildingsKilled);
            bw.Write(ts.AiDisabled);
            bw.Write(ts.ColorIndex);
            bw.Write(ts.IsSpectator);

            bw.Write(ts.Tags.Count);
            foreach (string tag in ts.Tags)
                bw.Write(tag);

            bw.Write(ts.GlobalResources.Count);
            foreach (var kv in ts.GlobalResources)
            {
                bw.Write(kv.Key);
                bw.Write(kv.Value);
            }
        }

        // Reclaim tiles & cleared terrain tiles
        bw.Write(_reclaimTileTargets.Count);
        foreach (var kv in _reclaimTileTargets)
        {
            bw.Write(slotToIdx.TryGetValue(kv.Key, out int bIdx) ? bIdx : -1);
            bw.Write(kv.Value.TileX);
            bw.Write(kv.Value.TileY);
        }
        bw.Write(_reclaimTileHp.Count);
        foreach (var kv in _reclaimTileHp)
        {
            bw.Write(kv.Key);
            bw.Write(kv.Value.Hp);
            bw.Write(kv.Value.MaxHp);
            bw.Write(kv.Value.Credits);
        }
        bw.Write(_clearedTerrainTiles.Count);
        foreach (var (tx, ty) in _clearedTerrainTiles)
        {
            bw.Write(tx);
            bw.Write(ty);
        }

        // Pending targeted unloads
        bw.Write(_pendingTargetedUnload.Count);
        foreach (var kv in _pendingTargetedUnload)
        {
            bw.Write(slotToIdx.TryGetValue(kv.Key, out int trIdx) ? trIdx : -1);
            bw.Write(kv.Value.X);
            bw.Write(kv.Value.Y);
        }

        // CustomUnitRuntime entries
        var activeCustom = new List<(int SavedIdx, CustomUnitRuntime Rt)>();
        for (int i = 0; i < savedSlots.Count; i++)
        {
            int s = savedSlots[i];
            if (_customUnits.TryGetValue(s, out CustomUnitRuntime? rt))
                activeCustom.Add((i, rt));
        }
        bw.Write(activeCustom.Count);
        foreach (var (savedIdx, rt) in activeCustom)
        {
            bw.Write(savedIdx);
            bw.Write(_needsCustomStep[savedSlots[savedIdx]]);
            bw.Write(rt.GlobalActionCooldown);
            bw.Write(rt.MoveSpeedOverride);
            bw.Write(rt.LastKnownHp);
            bw.Write(rt.NeedsInitLifecycle);
            bw.Write(rt.CompleteAndActiveFired);

            bw.Write(rt.Resources?.Count ?? 0);
            if (rt.Resources != null)
            {
                foreach (var kv in rt.Resources)
                {
                    bw.Write(kv.Key);
                    bw.Write(kv.Value);
                }
            }

            bw.Write(rt.Memory != null);
            rt.Memory?.ExportState(bw, slotToIdx);

            bw.Write(rt.StatusEffects?.Count ?? 0);
            if (rt.StatusEffects != null)
            {
                foreach (UnitStatusEffect eff in rt.StatusEffects)
                {
                    bw.Write((byte)eff.Kind);
                    bw.Write(eff.Multiplier);
                    bw.Write(eff.TagOrAction ?? "");
                    bw.Write(eff.IsTagFilter);
                    bw.Write(eff.RemainingSeconds);
                    bw.Write(eff.TotalSeconds);
                }
            }

            bw.Write(rt.Attachments?.Count ?? 0);
            if (rt.Attachments != null)
            {
                foreach (var (slotName, child) in rt.Attachments)
                {
                    bw.Write(slotName);
                    bw.Write(world.Store.IsAlive(child) && slotToIdx.TryGetValue(child.Index, out int cIdx) ? cIdx : -1);
                }
            }

            bw.Write(rt.DynamicTags?.Count ?? 0);
            if (rt.DynamicTags != null)
            {
                foreach (string dt in rt.DynamicTags)
                    bw.Write(dt);
            }

            bw.Write(rt.ActionQueue?.Count ?? 0);
            if (rt.ActionQueue != null)
            {
                foreach (ActionQueueEntry aq in rt.ActionQueue)
                {
                    bw.Write(aq.Action.Name);
                    bw.Write(aq.OriginalTypeId);
                    bw.Write(aq.HasTemporaryConvert);
                    bw.Write(aq.HasTargetPos);
                    bw.Write(aq.TargetX);
                    bw.Write(aq.TargetY);
                    bw.Write(aq.ProgressSeconds);
                    bw.Write(aq.TotalSeconds);
                    bw.Write(aq.SavedMaxSpeed);
                    bw.Write(aq.SavedSpeedValid);
                }
            }
        }
    }

    public void ImportTeamAndCustomState(
        BinaryReader br,
        SimWorld world,
        RwUnitRegistry registry,
        UnitHandle[] spawnedHandles)
    {
        TeamUnitCap = br.ReadInt32();
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamState ts = _teams[t];
            ts.Alliance = br.ReadInt32();
            ts.Credits = br.ReadDouble();
            int savedUnitCount = br.ReadInt32();
            ts.UnitCount = savedUnitCount;
            ts.Defeated = br.ReadBoolean();
            ts.UnitsCreated = br.ReadInt32();
            ts.BuildingsBuilt = br.ReadInt32();
            ts.UnitsLost = br.ReadInt32();
            ts.BuildingsLost = br.ReadInt32();
            ts.UnitsKilled = br.ReadInt32();
            ts.BuildingsKilled = br.ReadInt32();
            ts.AiDisabled = br.ReadBoolean();
            ts.ColorIndex = br.ReadInt32();
            ts.IsSpectator = br.ReadBoolean();

            ts.Tags.Clear();
            int tagCount = br.ReadInt32();
            for (int k = 0; k < tagCount; k++)
                ts.Tags.Add(br.ReadString());

            ts.GlobalResources.Clear();
            int grCount = br.ReadInt32();
            for (int k = 0; k < grCount; k++)
                ts.GlobalResources[br.ReadString()] = br.ReadSingle();
        }

        _reclaimTileTargets.Clear();
        int rtCount = br.ReadInt32();
        for (int i = 0; i < rtCount; i++)
        {
            int bIdx = br.ReadInt32();
            int tx = br.ReadInt32();
            int ty = br.ReadInt32();
            if ((uint)bIdx < (uint)spawnedHandles.Length && spawnedHandles[bIdx].IsValid)
                _reclaimTileTargets[spawnedHandles[bIdx].Index] = (tx, ty);
        }

        _reclaimTileHp.Clear();
        int rhpCount = br.ReadInt32();
        for (int i = 0; i < rhpCount; i++)
            _reclaimTileHp[br.ReadInt32()] = (br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        _clearedTerrainTiles.Clear();
        int clrCount = br.ReadInt32();
        for (int i = 0; i < clrCount; i++)
        {
            int tx = br.ReadInt32();
            int ty = br.ReadInt32();
            if (world.CurrentMap != null)
                ClearReclaimedTerrainTile(world, world.CurrentMap, tx, ty);
        }

        _pendingTargetedUnload.Clear();
        int ptuCount = br.ReadInt32();
        for (int i = 0; i < ptuCount; i++)
        {
            int trIdx = br.ReadInt32();
            float ux = br.ReadSingle();
            float uy = br.ReadSingle();
            if ((uint)trIdx < (uint)spawnedHandles.Length && spawnedHandles[trIdx].IsValid)
                _pendingTargetedUnload[spawnedHandles[trIdx].Index] = (ux, uy);
        }

        _customUnits.Clear();
        int cuCount = br.ReadInt32();
        for (int i = 0; i < cuCount; i++)
        {
            int savedIdx = br.ReadInt32();
            bool needsStep = br.ReadBoolean();
            float globalCd = br.ReadSingle();
            float spdOv = br.ReadSingle();
            float lastHp = br.ReadSingle();
            bool needsInit = br.ReadBoolean();
            bool compFired = br.ReadBoolean();

            UnitHandle uh = (uint)savedIdx < (uint)spawnedHandles.Length ? spawnedHandles[savedIdx] : UnitHandle.Invalid;
            CustomUnitRuntime? rt = uh.IsValid ? new CustomUnitRuntime
            {
                GlobalActionCooldown = globalCd,
                MoveSpeedOverride = spdOv,
                LastKnownHp = lastHp,
                NeedsInitLifecycle = needsInit,
                CompleteAndActiveFired = compFired
            } : null;

            int resN = br.ReadInt32();
            if (resN > 0 && rt != null) rt.Resources = new Dictionary<string, float>(resN, StringComparer.OrdinalIgnoreCase);
            for (int r = 0; r < resN; r++)
            {
                string rk = br.ReadString();
                float rv = br.ReadSingle();
                rt?.Resources?.Add(rk, rv);
            }

            bool hasMem = br.ReadBoolean();
            if (hasMem)
            {
                var mem = new UnitMemoryStore();
                mem.ImportState(br, sIdx =>
                    ((uint)sIdx < (uint)spawnedHandles.Length && spawnedHandles[sIdx].IsValid)
                        ? (spawnedHandles[sIdx].Index, spawnedHandles[sIdx].Generation)
                        : (-1, 0u));
                if (rt != null) rt.Memory = mem;
            }

            int effN = br.ReadInt32();
            if (effN > 0 && rt != null) rt.StatusEffects = new List<UnitStatusEffect>(effN);
            for (int e = 0; e < effN; e++)
            {
                var eff = new UnitStatusEffect
                {
                    Kind = (StatusEffectKind)br.ReadByte(),
                    Multiplier = br.ReadSingle(),
                    TagOrAction = br.ReadString(),
                    IsTagFilter = br.ReadBoolean(),
                    RemainingSeconds = br.ReadSingle(),
                    TotalSeconds = br.ReadSingle()
                };
                rt?.StatusEffects?.Add(eff);
            }

            int attN = br.ReadInt32();
            if (attN > 0 && rt != null) rt.Attachments = new List<(string, UnitHandle)>(attN);
            for (int a = 0; a < attN; a++)
            {
                string sn = br.ReadString();
                int cIdx = br.ReadInt32();
                if (rt != null && (uint)cIdx < (uint)spawnedHandles.Length && spawnedHandles[cIdx].IsValid)
                    rt.Attachments!.Add((sn, spawnedHandles[cIdx]));
            }

            int dtN = br.ReadInt32();
            if (dtN > 0 && rt != null) rt.DynamicTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < dtN; d++)
                rt?.DynamicTags?.Add(br.ReadString());

            int aqN = br.ReadInt32();
            if (aqN > 0 && rt != null) rt.ActionQueue = new List<ActionQueueEntry>(aqN);
            for (int q = 0; q < aqN; q++)
            {
                string actName = br.ReadString();
                ushort origType = br.ReadUInt16();
                bool hasTemp = br.ReadBoolean();
                bool hasPos = br.ReadBoolean();
                float tx = br.ReadSingle();
                float ty = br.ReadSingle();
                float prog = br.ReadSingle();
                float tot = br.ReadSingle();
                float savedSpd = br.ReadSingle();
                bool savedValid = br.ReadBoolean();

                if (rt != null && uh.IsValid)
                {
                    RwUnitDef? uDef = registry.GetUnitById(origType != 0 ? origType : world.Store.TypeId[uh.Index])
                                      ?? registry.GetUnitById(world.Store.TypeId[uh.Index]);
                    ActionDef? act = uDef != null ? FindAction(uDef, actName) : null;
                    if (act != null)
                    {
                        rt.ActionQueue!.Add(new ActionQueueEntry
                        {
                            Action = act,
                            OriginalTypeId = origType,
                            HasTemporaryConvert = hasTemp,
                            HasTargetPos = hasPos,
                            TargetX = tx,
                            TargetY = ty,
                            ProgressSeconds = prog,
                            TotalSeconds = tot,
                            SavedMaxSpeed = savedSpd,
                            SavedSpeedValid = savedValid
                        });
                    }
                }
            }

            if (rt != null && uh.IsValid)
            {
                _customUnits[uh.Index] = rt;
                _needsCustomStep[uh.Index] = needsStep;
            }
        }
    }
}
