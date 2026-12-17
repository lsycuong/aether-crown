using System;
using System.IO;

namespace AetherCrown.SimCore;

public sealed partial class TriggerEngine
{
    public void ExportState(BinaryWriter bw)
    {
        bw.Write((byte)Outcome);
        bw.Write(SuspendWinLose);
        bw.Write(TriggeredCount);
        bw.Write(SurvivalAiTeam);
        bw.Write(SurvivalWave);
        bw.Write(SurvivalTimerSec);
        bw.Write(SurvivalWaveIntervalSec);
        bw.Write(SurvivalNoTimer);
        bw.Write(SurvivalIsPaused);
        bw.Write(NextWaveName ?? "");
        bw.Write(NextWaveSummary ?? "");

        bw.Write(_classicSurvivalWaves);
        bw.Write(_classicIndex);
        bw.Write(_classicCount);
        bw.Write(_classicTier);
        bw.Write(_dynamicWaveIndex);
        bw.Write(_spawnLocked);
        bw.Write(_triggerPollAccumSec);
        bw.Write(_winCheckAccumSec);
        bw.Write(_firstTickPending);
        bw.Write(_postSpawnApplied);

        bw.Write(Objectives.Count);
        for (int i = 0; i < Objectives.Count; i++)
        {
            bw.Write(Objectives[i].Id);
            bw.Write(Objectives[i].Completed);
        }

        bw.Write(MessageLog.Count);
        for (int i = 0; i < MessageLog.Count; i++)
            bw.Write(MessageLog[i]);

        bw.Write(ActiveMapTexts.Count);
        for (int i = 0; i < ActiveMapTexts.Count; i++)
        {
            bw.Write(ActiveMapTexts[i].Id);
            bw.Write(ActiveMapTexts[i].Visible);
            bw.Write(ActiveMapTexts[i].Text);
        }

        bw.Write(_triggers.Count);
        for (int i = 0; i < _triggers.Count; i++)
        {
            RuntimeTrigger tr = _triggers[i];
            bw.Write(tr.Id);
            bw.Write(tr.CurrentlyActive);
            bw.Write(tr.EverActivated);
            bw.Write(tr.DelayStarted);
            bw.Write(tr.DelayTimerSec);
            bw.Write(tr.WarmupTimerSec);
            bw.Write(tr.TimeSinceLastFireSec);
            bw.Write(tr.TimeSinceFirstActivateSec);
            bw.Write(tr.RemainingRepeats);
            bw.Write(tr.LinkedFireCount);
            bw.Write(tr.FiredSourceIds.Count);
            foreach (string fid in tr.FiredSourceIds)
                bw.Write(fid);
        }
    }

    public void ImportState(BinaryReader br)
    {
        Outcome = (MatchOutcome)br.ReadByte();
        SuspendWinLose = br.ReadBoolean();
        TriggeredCount = br.ReadInt32();
        SurvivalAiTeam = br.ReadInt32();
        SurvivalWave = br.ReadInt32();
        SurvivalTimerSec = br.ReadSingle();
        SurvivalWaveIntervalSec = br.ReadSingle();
        SurvivalNoTimer = br.ReadBoolean();
        SurvivalIsPaused = br.ReadBoolean();
        NextWaveName = br.ReadString();
        NextWaveSummary = br.ReadString();

        _classicSurvivalWaves = br.ReadBoolean();
        _classicIndex = br.ReadInt32();
        _classicCount = br.ReadInt32();
        _classicTier = br.ReadInt32();
        _dynamicWaveIndex = br.ReadInt32();
        _spawnLocked = br.ReadBoolean();
        _triggerPollAccumSec = br.ReadSingle();
        _winCheckAccumSec = br.ReadSingle();
        _firstTickPending = br.ReadBoolean();
        _postSpawnApplied = br.ReadBoolean();

        int objCount = br.ReadInt32();
        for (int i = 0; i < objCount; i++)
        {
            string id = br.ReadString();
            bool comp = br.ReadBoolean();
            for (int j = 0; j < Objectives.Count; j++)
                if (string.Equals(Objectives[j].Id, id, StringComparison.OrdinalIgnoreCase))
                    Objectives[j].Completed = comp;
        }

        MessageLog.Clear();
        int logCount = br.ReadInt32();
        for (int i = 0; i < logCount; i++)
            MessageLog.Add(br.ReadString());

        int txtCount = br.ReadInt32();
        for (int i = 0; i < txtCount; i++)
        {
            string id = br.ReadString();
            bool vis = br.ReadBoolean();
            string txt = br.ReadString();
            for (int j = 0; j < ActiveMapTexts.Count; j++)
            {
                if (string.Equals(ActiveMapTexts[j].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    ActiveMapTexts[j].Visible = vis;
                    ActiveMapTexts[j].Text = txt;
                }
            }
        }

        int trCount = br.ReadInt32();
        for (int i = 0; i < trCount; i++)
        {
            string id = br.ReadString();
            bool curAct = br.ReadBoolean();
            bool everAct = br.ReadBoolean();
            bool delStart = br.ReadBoolean();
            float delTimer = br.ReadSingle();
            float warmTimer = br.ReadSingle();
            float sinceFire = br.ReadSingle();
            float sinceFirst = br.ReadSingle();
            int remRep = br.ReadInt32();
            int linked = br.ReadInt32();
            int firedN = br.ReadInt32();
            var firedIds = new string[firedN];
            for (int k = 0; k < firedN; k++) firedIds[k] = br.ReadString();

            if (_triggerById.TryGetValue(id, out RuntimeTrigger? tr))
            {
                tr.CurrentlyActive = curAct;
                tr.EverActivated = everAct;
                tr.DelayStarted = delStart;
                tr.DelayTimerSec = delTimer;
                tr.WarmupTimerSec = warmTimer;
                tr.TimeSinceLastFireSec = sinceFire;
                tr.TimeSinceFirstActivateSec = sinceFirst;
                tr.RemainingRepeats = remRep;
                tr.LinkedFireCount = linked;
                tr.FiredSourceIds.Clear();
                foreach (string fid in firedIds) tr.FiredSourceIds.Add(fid);
            }
        }
    }
}
