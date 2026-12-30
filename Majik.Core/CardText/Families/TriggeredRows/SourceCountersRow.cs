using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Put counters on the source (CR 122.1, 201.5). Markers can join a step that counts them.</summary>
internal sealed class SourceCountersRow : TriggerInstructionRow
{
    internal override string Id => "source-counters";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["put "];

    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.PutCounters put && put.Counter == CounterType.PlusOnePlusOne;
    internal override bool Joins(EffectDef effect) => effect is EffectDef.PutCounters put
        && put.Counter != CounterType.MinusOneMinusOne && (Matches(effect) || IsMarkerPlacement(effect));

    internal static bool IsMarkerPlacement(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not (null or "it") }, Count: 1 } put
        && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker };
    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.PutCountedCounters
        { Who: Affected.ThisObject self, Count: QuantityDef.ControlledByNamedPlayer count }
        ? Changes(self) | (count.Who switch
        {
            QuantityDef.CountedPlayer.AttackedPlayer => TriggerOffer.Attack,
            QuantityDef.CountedPlayer.TurnPlayer => TriggerOffer.TurnPlayer,
            _ => TriggerOffer.Player,
        })
        : effect is EffectDef.PutCountedCounters counted ? Changes(counted.Who) | counted.EventAmountNeeds
        : Changes((effect as EffectDef.PutCounters)?.Who);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters
        or EffectDef.PutCountedCounters { Who: Affected.ThisObject, Count: QuantityDef.ControlledByNamedPlayer or QuantityDef.TriggeringEventAmount };
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject, Count: > 0 } put
            && (put.Counter == CounterType.PlusOnePlusOne || put.Counter == CounterType.MinusOneMinusOne)
        || IsMarkerPlacement(effect)
        || effect is EffectDef.PutCountedCounters
        {
            Who: Affected.ThisObject { PrintedReference: { Length: > 0 } },
            Count: QuantityDef.ControlledByNamedPlayer or QuantityDef.TriggeringEventAmount,
        };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is EffectDef.PutCounters put && put.Counter == CounterType.MinusOneMinusOne
            ? trigger is TriggerDef.AttacksOrBlocksSelf
            : IsMarkerPlacement(effect) ? condition is ConditionDef.EntrantComparedWithSource
            : effect is not EffectDef.PutCountedCounters || condition is null;

    private const string Put = "put ";
    private const string On = " on ";
    private const string ForEach = " for each ";
    private const string ThatMany = "that many ";

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        if (text.AsSpan(Put.Length).StartsWith(ThatMany, StringComparison.Ordinal)) return ReadEventAmount(phrase, session);
        var each = text.IndexOf(ForEach, StringComparison.Ordinal);
        if (each < 0) return null;
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (on <= Put.Length || on + On.Length >= each
            || NamedPlayerCountWords.Read(text[(each + ForEach.Length)..], plural: false) is not { } count
            || PutCountersEffectFamily.ReadCounter(text[Put.Length..on], onSource: true) is not { Count: 1 } counter
            || EffectPhrases.Subject(session, phrase, text[(on + On.Length)..each]) is not Affected.ThisObject self)
            return null;
        return new EffectDef.PutCountedCounters(self, counter.Counter, count);
    }

    private static EffectDef? ReadEventAmount(Phrase phrase, Grammar.Session session)
    {
        if (!QuantityDef.TriggeringEventAmount.CanRead(phrase.EventAmount)) return null;
        var counterAt = Put.Length + ThatMany.Length;
        var on = phrase.Text.IndexOf(On, counterAt, StringComparison.Ordinal);
        if (on < 0 || PutCountersEffectFamily.ReadCounter("two " + phrase.Text[counterAt..on], onSource: true)
            is not { Counter: var counter } || EffectPhrases.Subject(session, phrase, phrase.Text[(on + On.Length)..])
            is not Affected.ThisObject { PrintedReference: not (null or "it") } source)
            return null;
        return new EffectDef.PutCountedCounters(source, counter, new QuantityDef.TriggeringEventAmount(phrase.EventAmount));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PutCountedCounters { Who: Affected.ThisObject source, Count: QuantityDef.TriggeringEventAmount } batch
            && PutCountersEffectFamily.PrintCounter(batch.Counter, 2, onSource: true) is { } plural
        ? $"{Put}{ThatMany}{plural["two ".Length..]}{On}{renderer.Render(NodeKind.Filter, source)}"
        : effect is EffectDef.PutCountedCounters
        { Who: Affected.ThisObject self, Count: QuantityDef.ControlledByNamedPlayer count } put
        && PutCountersEffectFamily.PrintCounter(put.Counter, 1, onSource: true) is { } counters
        && count.CountedNoun(plural: false) is { } noun
        ? $"{Put}{counters}{On}{renderer.Render(NodeKind.Filter, self)}{ForEach}{noun}" : null;
}
