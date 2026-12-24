using Majik.Core.Players.Agents;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

using Majik.Core.Game;
using Majik.Core.CardData.SpellTemplates;
namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Ancient Stirrings (Rise of the Eldrazi, {G}).
///
/// Sorcery. Oracle text:
///   "Look at the top five cards of your library. You may reveal a
///    colorless card from among them and put it into your hand. Then
///    put the rest on the bottom of your library in a random order."
///
/// The whole card is one call of <see cref="RevealAndChoose.LookRevealAndTakeAsync"/>.
/// </summary>
[CardName("Ancient Stirrings")]
public static class AncientStirringsFactory
{
    /// <summary>
    /// Construct Ancient Stirrings owned and controlled by <paramref name="owner"/>.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(name: "Ancient Stirrings", manaCost: "{G}");
        card.SetOwner(owner);
        card.SetController(owner);

        return card;
    }

    /// <summary>Selector signature: from the peeked up-to-5 cards, choose
    /// (toHand, toBottomInOrder). Implementations must return cards that
    /// partition the input — no duplicates, no extras. <c>toHand</c> is
    /// 0 or 1 cards; <c>toBottom</c> is the remainder in the order they
    /// should be re-appended to the bottom of the library.</summary>

    public static SpellDefinition Definition(SpellBindContext ctx) => new(
        Modes: Array.Empty<string>(), HasVariableX: false, TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: _ => BuildResolveEffect(ctx.Caster));

    /// <summary>CR 401.4, 608.2d, 701.20a: may reveal a colorless card into hand; the rest on the bottom in any order.</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return
        [
            new Effect("Ancient Stirrings", async ctx => await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.YouOf(caster), 5,
                static c => CardColors.GetColors(c).Count == 0, "colorless card", "Ancient Stirrings", max: 1, anyOrder: true).ConfigureAwait(false)),
        ];
    }
}
