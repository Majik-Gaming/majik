using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

using Majik.Core.Game;
using Majik.Core.CardData.SpellTemplates;
namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Anticipate (Magic Origins / Fate Reforged, {1}{U}).
///
/// Instant. Oracle text (Scryfall):
///   "Look at the top three cards of your library. Put one of them into
///    your hand and the rest on the bottom of your library in any order."
///
/// The whole card is one call of <see cref="RevealAndChoose.LookRevealAndTakeAsync"/>.
/// </summary>
[CardName("Anticipate")]
public static class AnticipateFactory
{
    public const string CardName = "Anticipate";
    public const string PrintedManaCost = "{1}{U}";
    private const int LookAtCount = 3;

    /// <summary>CardDef DSL — card shape only. Resolve effect lives in
    /// <see cref="BuildResolveEffect"/>.</summary>
    public static CardDef Define() => CardDef.Instant(CardName, PrintedManaCost);

    public static Instant Create(Player owner) =>
        (Instant)CardDefRuntime.Build(Define(), owner);

    /// <summary>
    /// Build Anticipate's resolve effect — peek top 3, agent picks one for
    /// the hand, the rest go to the bottom of the library.
    /// </summary>

    public static SpellDefinition Definition(SpellBindContext ctx) => new(
        Modes: Array.Empty<string>(), HasVariableX: false, TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: _ => BuildResolveEffect(ctx.Caster));

    /// <summary>CR 401.4: one of the three into hand; the rest on the bottom in any order.</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return
        [
            new Effect("Anticipate", async ctx => await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.YouOf(caster), 3,
                static _ => true, "card to put into your hand", "Anticipate", max: 1, anyOrder: true, mustTake: true, revealTaken: false).ConfigureAwait(false)),
        ];
    }
}
