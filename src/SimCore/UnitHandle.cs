using System;

namespace AetherCrown.SimCore;

/// <summary>
/// Generational handle referencing a fixed slot in UnitStore.
/// Prevents stale references after a slot is despawned and reused.
/// </summary>
public readonly record struct UnitHandle(int Index, uint Generation)
{
    public static readonly UnitHandle Invalid = new(-1, 0u);
    public bool IsValid => Index >= 0 && Generation != 0u;
}
