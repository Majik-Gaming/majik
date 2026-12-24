using Majik.Core.Players.Agents;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

using Majik.Core.Game;
using Majik.Core.CardData.SpellTemplates;
namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Stock Up (Outlaws of Thunder Junction, {2}{U}).
///
/// Sorcery. Oracle text:
///   "Look at the top five cards of your library. Put two of them into your
///    hand and the rest on the bottom of your library in any order."
///
/// The whole card is one call of <see cref="RevealAndChoose.LookRevealAndTakeAsync"/>.
/// </summary>
[CardName("Stock Up")]
public static class StockUpFactory
{
    public const string CardName = "Stock Up";
    public const string PrintedManaCost = "{2}{U}";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "stock-up";

    private const int PeekAmount = 5;
    private const int HandAmount = 2;

    /// <summary>
    /// Base card shape (name / Sorcery type / {2}{U} cost) is materialised
    /// from the embedded JSON definition (<c>stock-up.json</c>) via
    /// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
    /// <see cref="CardDefinitionFactory.Build"/> (same posture as
    /// <see cref="ArdentPleaFactory"/>). The look-5 / hand-2 / bottom-rest
    /// resolve body lives in <see cref="BuildResolveEffect"/> because the JSON
    /// <c>AbilityDefinition</c> schema cannot express that shape yet.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var built = CardDefinitionFactory.Build(definition, owner);
        if (built is not Sorcery card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as a Sorcery but got "
                + $"'{built.GetType().Name}'.");
        }

        return card;
    }

    /// <summary>Selector signature: from the peeked cards, choose
    /// (toHand, toBottomInOrder). Implementations must return cards that
    /// partition the input (no duplicates, no extras).</summary>

    public static SpellDefinition Definition(SpellBindContext ctx) => new(
        Modes: Array.Empty<string>(), HasVariableX: false, TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: _ => BuildResolveEffect(ctx.Caster));

    /// <summary>CR 401.4, 609.3: two of the five into hand; the rest on the bottom in any order.</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return
        [
            new Effect("Stock Up", async ctx => await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.YouOf(caster), 5,
                static _ => true, "card to put into your hand", "Stock Up", max: 2, anyOrder: true, mustTake: true, revealTaken: false).ConfigureAwait(false)),
        ];
    }
}
