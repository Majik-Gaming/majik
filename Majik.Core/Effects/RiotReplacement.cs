using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>CR 702.136 and 614.12. Each Riot instance offers an additional counter or haste
/// before the permanent enters. The intent carries the answer until that entry commits.</summary>
internal sealed class RiotReplacement(Permanent card, string name, object key) : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    internal const string Keyword = "Riot";
    internal static bool IsKeyword(string name) => string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase);

    internal static bool Grants(ContinuousEffect effect) =>
        EntryKeywordChoices<RiotReplacement>.Grants(effect, Keyword);

    internal static EntryKeywordChoices<RiotReplacement> Choices() =>
        new(Keyword, static (card, name, key) => new(card, name, key));

    internal static bool MayApply(ZoneMoveIntent move, Permanent card) =>
        !card.HasLeftTheGame && (card.HasRiotMarker
            || EntryCounters.EnteringController(move, card)?.Game?.Services.Effects is { } effects
            && (effects.HasRegisteredRiotGrant
                || effects.HasRegisteredCopyEffect && CopyGifts.Latest(effects, card, asEntering: true) is not null));

    // CR 611.2a. This is a grant to the new object, with no duration (CR 707.2).
    internal static ContinuousEffectDef Haste { get; } = new(Selector.Source,
        [new LayerPart.Abilities(AbilityChange.AddKeywords(["Haste"]))], DurationDef.Indefinite);

    ICard? IReplacementSource.Source => card;
    string IReplacementSource.SourceName => $"Riot ({name})";
    public object Tag => key;
    public bool OneShot => false;
    public bool RequiresChoice => true;
    public bool AsksOnEveryPath => true;
    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) => true;
    public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;

    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (EntryCounters.EnteringController(intent, card) is not { HasLost: false } controller || !CanPut(intent, controller))
            return Choose(intent, addCounter: false);
        if (controller.Replacements?.AskNow is not { } ask || PlayerDecisions.Of(controller) is not { } decisions
            || !decisions.IsSeated(controller))
        {
            ZoneServiceRegistry.Get(controller)?.ReportChoiceSkipped(card, this);
            return Choose(intent, addCounter: false);
        }
        var addCounter = false;
        ask(async ct =>
        {
            addCounter = await EntryBatch.Ask(decisions, Question(controller), key, ct).ConfigureAwait(false);
            return true;
        });
        return Choose(intent, addCounter);
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        if (EntryCounters.EnteringController(intent, card) is not { HasLost: false } controller || !CanPut(intent, controller))
            return Choose(intent, addCounter: false);
        if (ctx.DecisionsOf(controller) is not { } decisions)
        {
            ZoneServiceRegistry.Get(controller)?.ReportChoiceSkipped(card, this);
            return Choose(intent, addCounter: false);
        }
        var addCounter = await EntryBatch.Ask(decisions, Question(controller, ctx.Game), key, ctx.Ct).ConfigureAwait(false);
        ctx.Ct.ThrowIfCancellationRequested();
        return Choose(intent, addCounter);
    }

    private bool CanPut(ZoneMoveIntent entry, Player controller) =>
        CountersService.CanPut(new CounterAddIntent(card, CounterType.PlusOnePlusOne, 1)
            { EnteringController = controller, PutBy = controller, EntryMove = entry }, controller.Replacements);

    private YesNo Question(Player controller, Majik.Core.Game.GameContext? view = null) =>
        new(controller, new(DecisionReason.AsEnters, $"Riot: Have {name} enter with an additional +1/+1 counter? Decline to give it haste.")
        {
            View = view,
            SourceName = name,
            Entering = card,
            HiddenWithEntrant = true,
        });

    private static ZoneMoveIntent Choose(ZoneMoveIntent intent, bool addCounter) => addCounter
        ? intent with { PlusOneCountersOnEnter = checked(intent.PlusOneCountersOnEnter + 1) }
        : intent.RiotHasteOnEntry ? intent : intent with { RiotHasteOnEntry = true };
}
