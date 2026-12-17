using System;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    private void TryInterceptNormalProjectileGrid(SimWorld world, int laserSlot, float range)
    {
        UnitStore store = world.Store;
        float lx = store.PosX[laserSlot];
        float ly = store.PosY[laserSlot];
        int myTeam = store.TeamId[laserSlot];
        int myAlliance = (uint)myTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[myTeam] : world.Economy.GetTeam(myTeam).Alliance;
        float rSq = range * range;

        float invCell = 1f / ProjGridCellSize;
        int minCx = Math.Clamp((int)((lx - range) * invCell), 0, _projGridW - 1);
        int maxCx = Math.Clamp((int)((lx + range) * invCell), 0, _projGridW - 1);
        int minCy = Math.Clamp((int)((ly - range) * invCell), 0, _projGridH - 1);
        int maxCy = Math.Clamp((int)((ly + range) * invCell), 0, _projGridH - 1);

        for (int cy = minCy; cy <= maxCy; cy++)
        {
            int rowBase = cy * _projGridW;
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                int cIdx = rowBase + cx;
                int sIdx = _projCellStart[cIdx];
                int eIdx = _projCellStart[cIdx + 1];
                for (int k = sIdx; k < eIdx; k++)
                {
                    int p = _projSortedSlots[k];
                    if (!Projectiles.Active[p] || Projectiles.DeflectionPower[p] < 0f) continue;
                    int pTeam = Projectiles.TeamId[p];
                    int pAlly = (uint)pTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[pTeam] : world.Economy.GetTeam(pTeam).Alliance;
                    if (pTeam == myTeam || pAlly == myAlliance) continue;

                    float dx = Projectiles.X[p] - lx;
                    float dy = Projectiles.Y[p] - ly;
                    if (dx * dx + dy * dy <= rSq)
                    {
                        store.Energy[laserSlot] -= 22f;
                        RecentVfx.Add(new VfxEvent(VfxKind.LaserIntercept, lx, ly, Projectiles.X[p], Projectiles.Y[p], 4f, myTeam, 0.14f));
                        RecentSounds.Add(new SoundEvent((k & 1) == 0 ? "laser_deflect" : "laser_deflect2", lx, ly));
                        Projectiles.Despawn(p);
                        InterceptedByLaserCount++;
                        return;
                    }
                }
            }
        }
    }

    private void TryInterceptNukeFast(SimWorld world, int antiNukeSlot, float range)
    {
        if (_nukeProjSlots.Count == 0) return;
        UnitStore store = world.Store;
        float ax = store.PosX[antiNukeSlot];
        float ay = store.PosY[antiNukeSlot];
        int myTeam = store.TeamId[antiNukeSlot];
        int myAlliance = (uint)myTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[myTeam] : world.Economy.GetTeam(myTeam).Alliance;
        float rSq = range * range;

        for (int i = 0; i < _nukeProjSlots.Count; i++)
        {
            int p = _nukeProjSlots[i];
            if (!Projectiles.Active[p] || Projectiles.Kind[p] != ProjectileKind.Nuke) continue;
            int pTeam = Projectiles.TeamId[p];
            int pAlly = (uint)pTeam < EconomyAndBuildSystem.MaxTeams ? _teamAlliances[pTeam] : world.Economy.GetTeam(pTeam).Alliance;
            if (pTeam == myTeam || pAlly == myAlliance) continue;

            float dx = Projectiles.X[p] - ax;
            float dy = Projectiles.Y[p] - ay;
            if (dx * dx + dy * dy <= rSq)
            {
                store.Ammo[antiNukeSlot]--;
                RecentVfx.Add(new VfxEvent(VfxKind.AntiNukeIntercept, ax, ay, Projectiles.X[p], Projectiles.Y[p], 16f, myTeam, 0.6f));
                RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, Projectiles.X[p], Projectiles.Y[p], Projectiles.X[p], Projectiles.Y[p], 90f, myTeam, 0.4f));
                RecentSounds.Add(new SoundEvent("laser_deflect2", ax, ay));
                Projectiles.Despawn(p);
                InterceptedNukesCount++;
                return;
            }
        }
    }

    private void TryInterceptNormalProjectile(SimWorld world, int laserSlot, float range)
    {
        UnitStore store = world.Store;
        float lx = store.PosX[laserSlot];
        float ly = store.PosY[laserSlot];
        int myTeam = store.TeamId[laserSlot];
        int myAlliance = world.Economy.GetTeam(myTeam).Alliance;
        float rSq = range * range;

        int pCount = Projectiles.ActiveCount;
        for (int i = 0; i < pCount; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            if (!Projectiles.Active[p] || Projectiles.Kind[p] == ProjectileKind.Nuke || Projectiles.DeflectionPower[p] < 0f) continue;
            int pTeam = Projectiles.TeamId[p];
            if (pTeam == myTeam || world.Economy.GetTeam(pTeam).Alliance == myAlliance) continue;

            float dx = Projectiles.X[p] - lx;
            float dy = Projectiles.Y[p] - ly;
            if (dx * dx + dy * dy <= rSq)
            {
                store.Energy[laserSlot] -= 22f;
                RecentVfx.Add(new VfxEvent(VfxKind.LaserIntercept, lx, ly, Projectiles.X[p], Projectiles.Y[p], 4f, myTeam, 0.14f));
                RecentSounds.Add(new SoundEvent((i & 1) == 0 ? "laser_deflect" : "laser_deflect2", lx, ly));
                Projectiles.Despawn(p);
                InterceptedByLaserCount++;
                return;
            }
        }
    }

    private void TryInterceptNuke(SimWorld world, int antiNukeSlot, float range)
    {
        UnitStore store = world.Store;
        float ax = store.PosX[antiNukeSlot];
        float ay = store.PosY[antiNukeSlot];
        int myTeam = store.TeamId[antiNukeSlot];
        int myAlliance = world.Economy.GetTeam(myTeam).Alliance;
        float rSq = range * range;

        int pCount = Projectiles.ActiveCount;
        for (int i = 0; i < pCount; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            if (!Projectiles.Active[p] || Projectiles.Kind[p] != ProjectileKind.Nuke) continue;
            int pTeam = Projectiles.TeamId[p];
            if (pTeam == myTeam || world.Economy.GetTeam(pTeam).Alliance == myAlliance) continue;

            float dx = Projectiles.X[p] - ax;
            float dy = Projectiles.Y[p] - ay;
            if (dx * dx + dy * dy <= rSq)
            {
                store.Ammo[antiNukeSlot]--;
                RecentVfx.Add(new VfxEvent(VfxKind.AntiNukeIntercept, ax, ay, Projectiles.X[p], Projectiles.Y[p], 16f, myTeam, 0.6f));
                RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, Projectiles.X[p], Projectiles.Y[p], Projectiles.X[p], Projectiles.Y[p], 90f, myTeam, 0.4f));
                RecentSounds.Add(new SoundEvent("laser_deflect2", ax, ay));
                Projectiles.Despawn(p);
                InterceptedNukesCount++;
                return;
            }
        }
    }
}
