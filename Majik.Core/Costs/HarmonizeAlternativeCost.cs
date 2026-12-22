using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.180a — harmonize: the card may be cast from its owner's graveyard by
/// paying the harmonize cost instead of its mana cost, and is exiled instead of
/// going anywhere else as it leaves the stack. The creature the caster may tap to
/// make it cost less is <see cref="HarmonizeTapCost"/>.
/// </summary>
public sealed class HarmonizeAlternativeCost : IAlternativeCost
{
    public string Description => $"Harmonize {AlternativeManaCost}";
    public ManaCost AlternativeManaCost { get; }

    public HarmonizeAlternativeCost(ManaCost harmonizeCost) =>
        AlternativeManaCost = harmonizeCost ?? throw new ArgumentNullException(nameof(harmonizeCost));

    public bool CanCastFor(ICard card, Player caster) =>
        card.Zone == ZoneType.Graveyard && ReferenceEquals(card.Owner, caster);

    public void OnResolved(ICard card, Player caster)
    {
        // As it resolves, exile the card instead of putting it anywhere else. The
        // other exits apply the same rule through Spells.SpellStackExit.
        if (card.Zone == ZoneType.Exile) return;
        Majik.Core.Spells.SpellStackExit.MoveWithoutEvents(card, ZoneType.Exile);
    }
}
