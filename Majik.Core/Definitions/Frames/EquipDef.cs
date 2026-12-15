using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>"Equip [cost]" (CR 702.6a): attach this Equipment to target creature you control, only when you
/// could cast a sorcery. <paramref name="Cost"/> is the printed mana cost ("{2}"). The line is a keyword line,
/// so the card carries the "Equip" keyword beside the ability, as a card built from its factory does.</summary>
public sealed record EquipDef(string Cost) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        context.AddMarker(new KeywordAbility("Equip", context.Card, context.Owner));
        context.Add(new EquipActivatedAbility((Permanent)context.Card, Cost));
    }
}
