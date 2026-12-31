using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>CR 614.12, 702.138c. The new permanent's controller chooses the counter during the entry.</summary>
internal sealed class EscapeEntryCounterChoice(ICard card, CounterType first, CounterType second)
    : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    ICard? IReplacementSource.Source => card;
    public ICard EntryAbilitySource => card;
    public object Tag => this;
    public bool OneShot => false;
    public bool RequiresChoice => true;
    public bool AsksOnEveryPath => true;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, card)
        && intent is { FromZone: ZoneType.Stack, ToZone: ZoneType.Battlefield, Card: Card { WasCastForEscape: true } };

    public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;
    public ZoneMoveIntent IfNotAsked(ZoneMoveIntent intent, IReadOnlyList<object> history) => Apply(intent, useFirst: false);

    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (card is not Permanent permanent || EntryCounters.EnteringController(intent, permanent) is not { HasLost: false } chooser)
            return intent;
        if (chooser.Replacements?.AskNow is not { } ask || PlayerDecisions.Of(chooser) is not { } decisions
            || !decisions.IsSeated(chooser)) return IfNotAsked(intent, history);

        var answer = false;
        ask(async ct =>
        {
            answer = await EntryBatch.Ask(decisions, Question(chooser), Tag, ct).ConfigureAwait(false);
            return true;
        });
        return Apply(intent, answer);
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        if (card is not Permanent permanent || EntryCounters.EnteringController(intent, permanent) is not { HasLost: false } chooser)
            return intent;
        if (ctx.DecisionsOf(chooser) is not { } decisions) return IfNotAsked(intent, history);
        var answer = await EntryBatch.Ask(decisions, Question(chooser, ctx.Game), Tag, ctx.Ct).ConfigureAwait(false);
        ctx.Ct.ThrowIfCancellationRequested();
        return Apply(intent, answer);
    }

    private YesNo Question(Players.Player chooser, Game.GameContext? game = null) =>
        new(chooser, new(DecisionReason.AsEnters,
            $"{card.Name}: Choose a {first.Name} counter? Decline to choose a {second.Name} counter.")
        {
            View = game,
            SourceName = card.Name,
            Entering = card,
            HiddenWithEntrant = true,
        });

    private ZoneMoveIntent Apply(ZoneMoveIntent intent, bool useFirst) =>
        EntersWithCountersReplacement.Add(intent, useFirst ? first : second, 1);
}
