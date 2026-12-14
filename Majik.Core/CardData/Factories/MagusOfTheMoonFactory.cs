using Majik.Core.Targeting;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Magus of the Moon (Time Spiral / multiple reprints).
///
/// Creature — Human Wizard {2}{R}
/// 2/2
/// Oracle text: "Nonbasic lands are Mountains."
///
/// ## Implementation
///
/// Same Layer 4 type-changing effect as Blood Moon (CR 305.7 / 613.1d):
/// every nonbasic Land is a Mountain while Magus of the Moon is on the
/// battlefield, through the shared <see cref="LandTypeSetting"/>.
/// </summary>
[CardName("Magus of the Moon")]
public static class MagusOfTheMoonFactory
{
    public const string CardName = "Magus of the Moon";
    public const string Cost = "{2}{R}";

    private static readonly IReadOnlySet<CardSubtype> MountainOnly =
        new HashSet<CardSubtype> { CardSubtype.Mountain };

    /// <summary>The deck-build entry point: wired against the game's live
    /// services.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        // CR 305.7 / 611.3a — "Nonbasic lands are Mountains" while Magus of the
        // Moon is on the battlefield.
        ctx.WhileOnBattlefield(card, static (source, services) => LandTypeSetting.Apply(
            source, services.Effects, ObjectFilter.Is(CardType.Land) & !ObjectFilter.Is(CardSupertype.Basic), MountainOnly));
        return card;
    }

    /// <summary>The printed characteristics, with no game.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            CardName,
            Cost,
            power: 2,
            toughness: 2,
            subtypes: new[] { CardSubtype.Human, CardSubtype.Wizard });
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }
}
