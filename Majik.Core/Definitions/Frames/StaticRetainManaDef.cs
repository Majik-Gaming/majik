using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>While this ability exists, its controller keeps unspent mana of the given color (CR 106.4, 500.4, 611.3a).</summary>
public sealed record StaticRetainManaDef(ManaColor Color) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, source => [RuleEffects.RetainMana(source, Color)], requireAbility: true);
}
