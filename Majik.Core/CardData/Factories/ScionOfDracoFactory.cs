using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// A {12} artifact creature with flying. Its domain reduction is {2} for each distinct
/// basic land type among lands you control (CR 207.2c, 305.6, 601.2f).
/// </summary>
[CardName("Scion of Draco")]
public static class ScionOfDracoFactory
{
    private static readonly CostModifierDef Reduction = CostModifierFamily.ReadPrinted(1,
        "Domain — This spell costs {2} less to cast for each basic land type among lands you control.");

    public const string CardName = "Scion of Draco";
    public const string PrintedManaCost = "{12}";
    public const int Power = 4;
    public const int Toughness = 4;

    /// <summary>
    /// Construct Scion of Draco. The Domain cost reducer is attached as a
    /// <see cref="CostModifierAbility"/> using the whole-reducer shape:
    /// <c>reduction = 2 × CountDomain(caster)</c>.
    /// </summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Dragon });

        // CR 301.1 / 302.1 — Scion of Draco is an Artifact Creature. The
        // base Creature constructor only registers CardType.Creature;
        // additively flag the Artifact type for HasType lookups (mirrors
        // Wurmcoil Engine).
        card.AddCardType(CardType.Artifact);

        // CR 702.9 — Flying (printed).
        card.AddAbility(new Majik.Core.Abilities.KeywordAbility("Flying", card, owner));

        card.SetOwner(owner);
        card.SetController(owner);

        CostModifierFamily.Materialize(card, Reduction);

        return card;
    }
}
