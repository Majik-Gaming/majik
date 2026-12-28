using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Put a counter on the event's permanent, then reveal to the first land and put it onto the battlefield
/// tapped. The second instruction still happens if the permanent left (CR 400.7, 608.2c, 609.3).</summary>
internal sealed class CounterThenRevealFirstLandRow : TriggerInstructionRow
{
    internal const string Name = "counter-then-reveal-first-land";
    private const string Then = " on it, then ";

    internal override string Id => Name;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Object | TriggerOffer.WatchedEntryOrAttack;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) => CounterOf(effect) is not null;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) => condition is null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        const string put = "put ";
        var text = phrase.Text;
        if (phrase.Referent != Referent.TriggeringPermanent || !text.StartsWith(put, StringComparison.Ordinal)) return null;
        var then = text.IndexOf(Then, StringComparison.Ordinal);
        if (then <= put.Length
            || PutCountersEffectFamily.ReadCounter(text[put.Length..then], onSource: false) is not { Count: 1 } counter
            || counter.Counter != CounterType.PlusOnePlusOne
            || session.Read<EffectDef.RevealFirstLandTapped>(NodeKind.Effect, phrase with { Text = text[(then + Then.Length)..] }) is not { } reveal)
            return null;

        return new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PutCounters(new Affected.TriggeringPermanent("it"), counter.Counter, counter.Count), reveal));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        CounterOf(effect) is { } put
            ? $"put {PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: false)}{Then}"
                + renderer.Render(NodeKind.Effect, ((EffectDef.Sequence)effect).Steps[1])
            : null;

    internal static EffectDef.PutCounters? CounterOf(EffectDef effect) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.PutCounters { Who: Affected.TriggeringPermanent { PrintedReference: "it" }, Count: 1 } put,
                EffectDef.RevealFirstLandTapped],
        } && effect.GetType() == typeof(EffectDef.Sequence) && put.Counter == CounterType.PlusOnePlusOne ? put : null;
}
