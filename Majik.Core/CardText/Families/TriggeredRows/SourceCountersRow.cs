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
    internal override bool Joins(EffectDef effect) => effect is EffectDef.PutCounters && (Matches(effect) || IsMarkerPlacement(effect));

    internal static bool IsMarkerPlacement(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject { PrintedReference: not (null or "it") }, Count: 1 } put
        && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker };
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.AttachedHost } ? TriggerOffer.Host
        : effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer player } ? NamedPlayerWords.Needs(player.Wording)
        : effect is EffectDef.PutCountedCounters
        { Who: Affected.ThisObject self, Count: QuantityDef.ControlledByNamedPlayer count }
        ? Changes(self) | (count.Who switch
        {
            QuantityDef.CountedPlayer.AttackedPlayer => TriggerOffer.Attack,
            QuantityDef.CountedPlayer.TurnPlayer => TriggerOffer.TurnPlayer,
            _ => TriggerOffer.Player,
        })
        : effect is EffectDef.PutCountedCounters counted
            ? (counted.Who is Affected.TriggeringPermanent ? TriggerOffer.BattlefieldCreature : Changes(counted.Who))
                | counted.EventAmountNeeds
        : effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent } put
            ? put.Counter == CounterType.MinusZeroMinusTwo ? TriggerOffer.BattlefieldCreature : TriggerOffer.None
        : Changes((effect as EffectDef.PutCounters)?.Who);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters
        or EffectDef.PutCountedCounters { Who: Affected.TriggeringPermanent, Count: QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount }
        or EffectDef.PutCountedCounters { Who: Affected.ThisObject, Count: QuantityDef.ControlledByNamedPlayer or QuantityDef.TriggeringEventAmount or QuantityDef.TriggeringCombatDamage };
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject or Affected.TriggeringPermanent or Affected.AttachedHost, Count: > 0 } put
            && (put.Counter == CounterType.PlusOnePlusOne
                || put.Who is Affected.TriggeringPermanent && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker })
        || effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer { Wording: EventPlayerWording.DamageSourceController },
            Count: 1 } poison && poison.Counter == CounterType.Poison
        || effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent { PrintedReference: null }, Count: > 0 } watched
            && watched.Counter == CounterType.MinusZeroMinusTwo
        || IsMarkerPlacement(effect)
        || effect is EffectDef.PutCountedCounters { Who: Affected.TriggeringPermanent, Count: QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount }
        || effect is EffectDef.PutCountedCounters
        {
            Who: Affected.ThisObject { PrintedReference: { Length: > 0 } },
            Count: QuantityDef.ControlledByNamedPlayer or QuantityDef.TriggeringEventAmount or QuantityDef.TriggeringCombatDamage,
        };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        IsMarkerPlacement(effect) ? trigger is TriggerDef.WatchedDamage or TriggerDef.EachUpkeep
            || TriggerProduct.OffersOf(trigger).HasFlag(TriggerOffer.WatchedSubject)
            || condition is ConditionDef.EntrantComparedWithSource
        : effect is EffectDef.PutCounters placement && placement.Counter == CounterType.MinusZeroMinusTwo
            ? trigger is TriggerDef.BecomesTapped { Attached: "enchanted creature" }
        : effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent, Counter: var kind }
            ? trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
                || kind == CounterType.PlusOnePlusOne && trigger is TriggerDef.WatchedDamage { Referent: Referent.TriggeringPermanent }
                || kind == CounterType.PlusOnePlusOne
                    && TriggerProduct.OffersOf(trigger).HasFlag(TriggerOffer.WatchedEntryOrAttack)
            : effect is not EffectDef.PutCountedCounters || condition is null;

    internal override bool MayBeOptional(EffectDef effect) => IsMarkerPlacement(effect)
        || effect is EffectDef.PutCountedCounters { Who: Affected.ThisObject, Count: var amount } && QuantityDef.TriggeringEventAmount.IsDamage(amount);

    private const string Put = "put ";
    private const string On = " on ";
    private const string ForEach = " for each ";
    private const string ThatMany = "that many ";

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text == NamedPlayerWords.DamageSourceController + " gets a poison counter")
            return new EffectDef.PutCounters(new Affected.TriggeringPlayer(Wording: EventPlayerWording.DamageSourceController),
                CounterType.Poison, 1);
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        if (text.AsSpan(Put.Length).StartsWith(ThatMany, StringComparison.Ordinal)) return ReadEventAmount(phrase, session);
        if (phrase.Referent == Referent.TriggeringPermanent && text.IndexOf(On, StringComparison.Ordinal) is > 4 and var recipient
            && text[(recipient + On.Length)..] is ("it" or "that creature") and var creature
            && PutCountersEffectFamily.ReadCounter(text[Put.Length..recipient], onSource: true) is { } placement)
            return new EffectDef.PutCounters(new Affected.TriggeringPermanent(creature == "it" ? null : creature),
                placement.Counter, placement.Count);
        var each = text.IndexOf(ForEach, StringComparison.Ordinal);
        var on = text.IndexOf(On, StringComparison.Ordinal);
        if (each < 0)
            return on > Put.Length && phrase.Referent == Referent.TriggeringPermanent
                && QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount)
                && text[(on + On.Length)..] is "it" or "that creature"
                && PutCountersEffectFamily.ReadCounter(text[Put.Length..on], onSource: false) is { } fixedCount
                ? new EffectDef.PutCounters(new Affected.TriggeringPermanent(text[(on + On.Length)..]), fixedCount.Counter, fixedCount.Count)
                : null;
        if (on <= Put.Length || on + On.Length >= each
            || NamedPlayerCountWords.Read(text[(each + ForEach.Length)..], plural: false) is not { } count
            || PutCountersEffectFamily.ReadCounter(text[Put.Length..on], onSource: true) is not { Count: 1 } counter
            || EffectPhrases.Subject(session, phrase, text[(on + On.Length)..each]) is not Affected.ThisObject self)
            return null;
        return new EffectDef.PutCountedCounters(self, counter.Counter, count);
    }

    private static EffectDef? ReadEventAmount(Phrase phrase, Grammar.Session session)
    {
        var amount = QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount)
            ?? (QuantityDef.TriggeringEventAmount.CanRead(phrase.EventAmount)
                ? new QuantityDef.TriggeringEventAmount(phrase.EventAmount) : null);
        if (amount is null) return null;
        var counterAt = Put.Length + ThatMany.Length;
        var on = phrase.Text.IndexOf(On, counterAt, StringComparison.Ordinal);
        if (on < 0 || PutCountersEffectFamily.ReadCounter("two " + phrase.Text[counterAt..on], onSource: true)
            is not { Counter: var counter }) return null;
        var subject = phrase.Text[(on + On.Length)..];
        if (QuantityDef.TriggeringEventAmount.IsDamage(amount) && phrase.Referent == Referent.TriggeringPermanent
            && subject is "it" or "that creature") return new EffectDef.PutCountedCounters(new Affected.TriggeringPermanent(subject), counter, amount);
        return EffectPhrases.Subject(session, phrase, subject) is Affected.ThisObject { PrintedReference: not null } source
            && (source.PrintedReference != "it" || amount is QuantityDef.TriggeringCombatDamage)
            ? new EffectDef.PutCountedCounters(source, counter, amount) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer { Wording: EventPlayerWording.DamageSourceController },
            Count: 1 } poison && poison.Counter == CounterType.Poison ? NamedPlayerWords.DamageSourceController + " gets a poison counter"
        : effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent receiver } place
            && PutCountersEffectFamily.PrintCounter(place.Counter, place.Count, onSource: true) is { } fixedCount
            ? $"{Put}{fixedCount}{On}{receiver.InstructionWords(renderer)}"
        : effect is EffectDef.PutCountedCounters { Count: QuantityDef.TriggeringEventAmount or QuantityDef.TriggeringCombatDamage } batch
            && (batch.Who is Affected.ThisObject or Affected.TriggeringPermanent)
            && PutCountersEffectFamily.PrintCounter(batch.Counter, 2, onSource: true) is { } plural
        ? $"{Put}{ThatMany}{plural["two ".Length..]}{On}{batch.Who.InstructionWords(renderer)}"
        : effect is EffectDef.PutCountedCounters
        { Who: Affected.ThisObject self, Count: QuantityDef.ControlledByNamedPlayer count } put
        && PutCountersEffectFamily.PrintCounter(put.Counter, 1, onSource: true) is { } counters
        && count.CountedNoun(plural: false) is { } noun
        ? $"{Put}{counters}{On}{renderer.Render(NodeKind.Filter, self)}{ForEach}{noun}" : null;
}
