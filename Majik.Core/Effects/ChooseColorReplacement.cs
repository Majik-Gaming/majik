using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 614.12 — "as this enters, choose a color" replacement. Watches the
/// permanent's own ETB <see cref="ZoneMoveIntent"/> and, on the async
/// production path, prompts the controller's <see cref="IPlayerAgent"/> via
/// <see cref="IPlayerAgent.ChooseColorAsync"/> and stamps the pick onto the
/// shared <see cref="ColorChoice"/> that the permanent's synthesized
/// <see cref="ManaAbility"/> reads at activation time.
///
/// <para>
/// The choice is made "as this enters" (CR 614.12), so it resolves on the same
/// ETB intent that an "enters tapped" replacement sees — both fire in the same
/// <see cref="ReplacementBus.ApplyAsync{TIntent}"/> pass. This replacement does
/// NOT transform the intent (it doesn't tap, doesn't add counters, never
/// cancels) — it purely records the chosen colour as a side effect and passes
/// the intent through unchanged, so it composes cleanly with the enters-tapped
/// chain (the binder registers both for Sunken Citadel / Temple of the Dragon
/// Queen).
/// </para>
///
/// <para>
/// A definition's replacement also asks where no move can wait for an answer (<see cref="SynchronousChoices"/>);
/// without it the synchronous <see cref="Replace"/> path leaves the entry's color undefined.
/// </para>
/// </summary>
public sealed class ChooseColorReplacement : IReplacementEffect<ZoneMoveIntent>
{
    private readonly ICard _card;
    internal bool IsFor(ICard card) => ReferenceEquals(card, _card);
    private readonly ColorChoice _choice;

    internal void StampCopy(Timestamp copy) => _choice.StampCopy(copy);

    public ChooseColorReplacement(ICard card, ColorChoice choice)
    {
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _choice = choice ?? throw new ArgumentNullException(nameof(choice));
    }

    public ICard EntryAbilitySource => _card;
    public bool OneShot => false;
    public object? Tag => this;

    /// <summary>#3929 — "as it enters, choose a color": a player's choice.</summary>
    public bool RequiresChoice => true;

    /// <summary>Given by a definition: the choice is then made on every path that puts the card onto the battlefield,
    /// a token that is a copy of it included (CR 614.12, 707.2).</summary>
    internal ReplacementBus? SynchronousChoices { get; init; }
    public bool AsksOnEveryPath => SynchronousChoices is not null;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, _card)
        && intent.ToZone == ZoneType.Battlefield
        && intent.FromZone != ZoneType.Battlefield;

    /// <summary>
    /// Synchronous path — no <see cref="ResolutionContext"/> to prompt on. With <see cref="SynchronousChoices"/> the game
    /// asks and its thread waits (CR 616.1); otherwise nothing is chosen. The intent passes through unchanged.
    /// </summary>
    public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (SynchronousChoices?.AskNow is not { } askNow || (intent.Controller ?? _card.Owner) is not { } chooser
            || Decisions.PlayerDecisions.Of(chooser) is not { } decisions || !decisions.IsSeated(chooser))
            return intent;

        askNow(async ct =>
        {
            await ChooseAsync(chooser, decisions, view: null, ct).ConfigureAwait(false);
            return true;
        });
        return intent;
    }

    /// <summary>
    /// Async path (<see cref="ReplacementBus.ApplyAsync{TIntent}"/>) — genuinely
    /// <c>await</c>s the controller's agent so a human's colour choice never
    /// blocks a thread-pool thread on a sync-over-async bridge. Stamps the pick
    /// onto the shared <see cref="ColorChoice"/> and passes the intent through
    /// unchanged (CR 614.12 — choosing a colour doesn't change how the
    /// permanent enters; it only sets what its mana abilities later produce).
    /// </summary>
    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        var controller = intent.Controller ?? _card.Owner ?? ctx.Controller;
        // The entering permanent's controller chooses (CR 614.12), even when
        // the move resolves in another player's context (#4195).
        var decisions = controller is null ? null : ctx.DecisionsOf(controller);
        if (decisions is null) return intent;

        try
        {
            await ChooseAsync(controller!, decisions, ctx.Game, ctx.Ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch when (!ctx.IsAwaitedEntry)
        {
            // Outside an awaited entry, an agent fault leaves the choice undefined.
        }

        return intent;
    }

    private async ValueTask ChooseAsync(Players.Player chooser, Decisions.IDecisions decisions, Game.GameContext? view,
        CancellationToken ct)
    {
        var color = await decisions.Ask(
            new Majik.Core.Decisions.ChooseOne<Majik.Core.ValueObjects.ManaColor>(
                chooser,
                new Majik.Core.Decisions.DecisionContext(Majik.Core.Decisions.DecisionReason.Color, $"{_card.Name} — choose a color")
                {
                    View = view,
                    Intent = Majik.Core.Cards.BotIntent.Ramp,
                },
                Majik.Core.Decisions.ChannelAgent.FiveColors)
            {
                Suggested = _choice.Suggested,
            },
            ct).ConfigureAwait(false);
        _choice.Choose(color);
    }
}
