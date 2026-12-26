using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Recruitment Officer (The Brothers' War, {W}).
///
/// Creature — Human Soldier 2/1. Oracle text:
///   "{3}{W}: Look at the top four cards of your library. You may reveal a
///    creature card with mana value 3 or less from among them and put it into
///    your hand. Put the rest on the bottom of your library in a random order."
/// </summary>
[CardName("Recruitment Officer")]
public static class RecruitmentOfficerFactory
{
    public const string CardName = "Recruitment Officer";
    public const string PrintedManaCost = "{W}";
    public const string ActivationCost = "{3}{W}";
    public const int PeekCount = 4;
    public const int MaxManaValue = 3;

    /// <summary>
    /// Construct Recruitment Officer owned and controlled by
    /// <paramref name="owner"/>.
    /// </summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: 2,
            toughness: 1,
            subtypes: new[] { CardSubtype.Human, CardSubtype.Soldier });

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // {3}{W}: the printed ability.
        // ----------------------------------------------------------------
        var lookAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost(ActivationCost) },
            effects: BuildResolveEffect(card));

        card.AddAbility(lookAbility);

        return card;
    }

    /// <summary>The look, reveal and take of the activated ability, for <paramref name="source"/>'s controller.</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(ICard source) =>
    [
        new Effect(
            $"{CardName}: look at top 4, may reveal a creature with mana value 3 or less to hand",
            async ctx =>
            {
                await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.You(source), PeekCount, IsEligible,
                    "creature card with mana value 3 or less", CardName).ConfigureAwait(false);
            }),
    ];

    public static bool IsEligible(ICard card)
    {
        if (card == null) return false;
        if (!CurrentCharacteristics.HasType(card, CardType.Creature)) return false;
        // CR 202.3 — mana value is computed from the printed mana cost.
        // ICard only exposes the printed string; parse it once per
        // candidate (cheap — peeks are bounded to <see cref="PeekCount"/>).
        var mv = ValueObjects.ManaCost.Parse(card.ManaCost ?? string.Empty);
        return mv.TotalValue <= MaxManaValue;
    }
}
