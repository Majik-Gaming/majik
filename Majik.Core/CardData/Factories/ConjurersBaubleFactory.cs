using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Conjurer's Bauble. Artifact — {1}.
/// Oracle text:
///
///   "{T}, Sacrifice this artifact: Put up to one target card from your
///    graveyard on the bottom of your library. Draw a card."
///
/// The target is chosen as the ability is activated, and may be none
/// (CR 115.1b, 602.2b, 601.2c); it is chosen before the sacrifice is paid
/// (CR 601.2h), so the Bauble itself is not a choice. With a target that is
/// illegal as it resolves, the ability does not resolve and nothing is drawn
/// (CR 608.2b); with none chosen it resolves and draws.
/// </summary>
[CardName("Conjurer's Bauble")]
public static class ConjurersBaubleFactory
{
    public const string CardName = "Conjurer's Bauble";
    public const string PrintedManaCost = "{1}";

    /// <summary>
    /// Construct Conjurer's Bauble owned and controlled by
    /// <paramref name="owner"/>. Shape-only — no event bus, so the
    /// self-sacrifice cost publishes nothing (legacy posture; suitable for
    /// dispatcher / structural tests).
    /// </summary>
    public static Artifact Create(Player owner) => Create(owner, eventBus: null);

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c> as the effects-aware
    /// overload — see <see cref="FestivalCrasherFactory"/>). Threads
    /// <c>effects.EventBus</c> into the self-sacrifice cost so paying it
    /// publishes a <see cref="PermanentSacrificedEvent"/> (CR 701.16a)
    /// crediting the cost-payer — aristocrat payoffs then fire on the
    /// bauble's activation path.
    /// </summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner, effects?.EventBus);

    /// <summary>
    /// Canonical builder. <paramref name="eventBus"/> (when non-null) is
    /// threaded into the self-sacrifice <see cref="AdditionalCost"/> so the
    /// cost-payment path publishes a <see cref="PermanentSacrificedEvent"/>
    /// (CR 701.16a). Null preserves the legacy publish-nothing posture.
    /// </summary>
    public static Artifact Create(Player owner, IEventBus? eventBus)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var bauble = new Artifact(CardName, PrintedManaCost);
        bauble.SetOwner(owner);
        bauble.SetController(owner);

        bauble.AddAbility(new ActivatedAbility(
            source: bauble,
            controller: owner,
            costs: new ICost[]
            {
                AdditionalCost.Tap(bauble),
                // CR 701.16a — thread the in-scope bus so paying the sac cost
                // publishes PermanentSacrificedEvent for aristocrat payoffs.
                AdditionalCost.Sacrifice(bauble),
            },
            effects: new IEffect[] { new Effect($"{CardName}: bottom the target card, draw a card", RecycleAsync) },
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Target("up to one target card from your graveyard", min: 0, max: 1),
                    BotIntent.Tutor),
            }));

        return bauble;
    }

    private static async ValueTask RecycleAsync(ResolutionContext rc)
    {
        if (rc.ChosenTargets.SelectMany(static slot => slot).OfType<ICard>().FirstOrDefault() is { } card)
            await Fx.MoveToLibraryAsync(card, rc).ConfigureAwait(false);

        await Fx.DrawCardsAsync(rc.Controller, 1, rc).ConfigureAwait(false);
    }
}
