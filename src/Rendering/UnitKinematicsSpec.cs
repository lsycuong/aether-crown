using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public readonly record struct LegVisualSpec(
    int LegCell,
    float LegQuadSize,
    float LegImageWidth,
    float LegImageHeight,
    int FootCell,
    float FootQuadSize,
    int FootShadowCell,
    float FootShadowQuadSize,
    LegDef Def);

public readonly record struct ArmVisualSpec(
    int EndCell,
    float EndQuadSize,
    int EndShadowCell,
    float EndShadowQuadSize,
    int LegCell,
    float LegQuadSize,
    ArmDef Def);

public readonly record struct DecalVisualSpec(
    int Cell,
    int FrameCount,
    float QuadSize,
    int ShadowCell,
    float ShadowQuadSize,
    DecalDef Def);

public sealed class UnitKinematicsSpec
{
    public LegVisualSpec[]? Legs { get; init; }
    public ArmVisualSpec[]? Arms { get; init; }
    public DecalVisualSpec[]? Decals { get; init; }
    public DecalVisualSpec[]? ShadowDecals { get; init; }
    public DecalVisualSpec[]? BeforeBodyDecals { get; init; }
    public DecalVisualSpec[]? AfterBodyDecals { get; init; }
    public DecalVisualSpec[]? OnTopDecals { get; init; }
    public DecalVisualSpec[]? BeforeUiDecals { get; init; }
    public GraphicsAnimationDef? GraphicsAnim { get; init; }
    public IReadOnlyDictionary<string, AnimationDef>? NamedAnims { get; init; }
    public AnimationDef? MovingAnim { get; init; }
    public AnimationDef? IdleAnim { get; init; }
    public AnimationDef? AttackAnim { get; init; }
    public AnimationDef? QueuedUnitsAnim { get; init; }
    public AnimationDef? BuildingAnim { get; init; }
    public AnimationDef? CreatedAnim { get; init; }
    public bool LockBodyRotationWithMainTurret { get; init; }
    public bool LockLegRotationWithMainTurret { get; init; }
    public bool ImageBackAlwaysUseFullImage { get; init; }
    public bool DrawUnderAllLegs { get; init; }
    public bool DrawOverBodyLegs { get; init; }
    public bool DrawOverBodyArms { get; init; }
    public int TeamColoringMode { get; init; }

    public bool HasLegs => Legs != null && Legs.Length > 0;
    public bool HasArms => Arms != null && Arms.Length > 0;
    public bool HasDecals => Decals != null && Decals.Length > 0;
    public bool HasAnyKinematics => HasLegs || HasArms || (NamedAnims != null && NamedAnims.Count > 0) ||
                                    (GraphicsAnim != null && (GraphicsAnim.HasMoving || GraphicsAnim.HasIdle || GraphicsAnim.HasAttack));
}
