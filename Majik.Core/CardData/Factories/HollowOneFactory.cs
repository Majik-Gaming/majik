using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Hollow One ({5}).
///
/// Artifact Creature — Golem 4/4. Oracle text:
///   "This spell costs {2} less to cast for each card you've cycled or
///    discarded this turn.
///    Cycling {2}"
///
/// The reduction is the shared cost modifier over the turn's discards
/// (<see cref="CostAmount.CardsDiscarded"/>, CR 601.2f). Cycling discards the
/// card (CR 702.29a), so a cycled card is counted once.
/// </summary>
[CardName("Hollow One")]
public static class HollowOneFactory
{
    private static readonly CostModifierDef Reduction = CostModifierFamily.ReadPrinted(1,
        "This spell costs {2} less to cast for each card you've cycled or discarded this turn.");

    public const string CardName = "Hollow One";
    public const string PrintedManaCost = "{5}";
    public const int Power = 4;
    public const int Toughness = 4;

    /// <summary>The printed cycling cost (CR 702.29a).</summary>
    public const string CyclingCost = "{2}";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Golem });

        // CR 301.1 / 302.1 — Artifact Creature: additively flag the
        // Artifact type so HasType lookups + colour identity see both
        // types (mirrors Memnite / Frogmite / Vault Skirge).
        card.AddCardType(CardType.Artifact);

        card.SetOwner(owner);
        card.SetController(owner);

        CostModifierFamily.Materialize(card, Reduction);

        // CR 702.29 — Cycling {2}, the card's second printed line.
        Majik.Core.Keywords.CyclingFactory.Build(card, new ManaCostCost(CyclingCost));

        return card;
    }
}
