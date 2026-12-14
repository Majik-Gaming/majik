using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>"Equip [cost]" (CR 702.6a): attach this Equipment to target creature you control, only when you
/// could cast a sorcery. <paramref name="Cost"/> is the printed mana cost ("{2}").</summary>
public sealed record EquipDef(string Cost) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Add(new EquipActivatedAbility((Permanent)context.Card, Cost));
}
