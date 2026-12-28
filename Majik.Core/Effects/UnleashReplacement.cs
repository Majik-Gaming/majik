
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 702.98a, 614.1c — one optional addition to a permanent's entry event.</summary>
internal sealed class UnleashReplacement(Permanent card, string name, object key)
    : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    internal const string Keyword = "Unleash";

    internal static bool IsKeyword(string name) => string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase);

    internal static bool IsMarker(KeywordAbility marker) => marker.Arg is null && IsKeyword(marker.Keyword);

    internal static bool Grants(ContinuousEffect effect) =>
        EntryKeywordChoices<UnleashReplacement>.Grants(effect, Keyword);

    internal static EntryKeywordChoices<UnleashReplacement> Choices() =>
        new(Keyword, static (card, name, key) => new(card, name, key));

    ICard? IReplacementSource.Source => card;
    string IReplacementSource.SourceName => $"{Keyword} ({name})";
    public object Tag => key;
    public bool OneShot => false;
    public bool RequiresChoice => true;
    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) => true;
    public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;
    public ZoneMoveIntent IfNotAsked(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;

    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (EntryCounters.EnteringController(intent, card) is { } controller)
            ZoneServiceRegistry.Get(controller)?.ReportChoiceSkipped(card, this);
        return intent;
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        if (EntryCounters.EnteringController(intent, card) is not { HasLost: false } controller
            || ctx.DecisionsOf(controller) is not { } decisions)
            return intent;

        var question = new DecisionContext(DecisionReason.AsEnters,
            $"Unleash: Have {name} enter with an additional +1/+1 counter?")
        {
            View = ctx.Game,
            SourceName = name,
            HiddenWithEntrant = true,
        };
        var accepted = await EntryBatch.Ask(decisions, new YesNo(controller, question), key, ctx.Ct).ConfigureAwait(false);
        ctx.Ct.ThrowIfCancellationRequested();
        return accepted
            ? intent with { PlusOneCountersOnEnter = checked(intent.PlusOneCountersOnEnter + 1) }
            : intent;
    }

    internal static bool MayApply(ZoneMoveIntent move, Permanent card) =>
        !card.HasLeftTheGame && (card.HasUnleashMarker
            || Layers.Legacy.LegacyBoard.EntryStaticsGrantKeyword(move, card, Keyword)
            || EntryCounters.EnteringController(move, card)?.Game?.Services.Effects is { } effects
            && (effects.HasRegisteredUnleashGrant
                || effects.HasRegisteredCopyEffect && CopyGifts.Latest(effects, card, asEntering: true) is not null));
}
