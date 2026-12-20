using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>An additional land play on each of the controller's turns while the ability exists (CR 305.2a, 611.3a).</summary>
public sealed record StaticAdditionalLandPlayDef : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, static source => [RuleEffects.AdditionalLandPlay(source)], requireAbility: true);
}
