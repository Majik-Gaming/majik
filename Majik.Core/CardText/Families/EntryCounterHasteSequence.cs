using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Two ordered instructions on the same entrant (CR 400.7, 603.6a, 608.2c, 514.2).</summary>
internal static class EntryCounterHasteSequence
{
    private const string Next = ". It ";

    internal static bool AppliesTo(TriggerDef trigger) => trigger is TriggerDef.ObjectEnters
    {
        Whose: TriggerPlayer.You, Another: true, OrSelf: false, OneOrMore: false, Under: false, PrintedReference: null,
        What: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.Not(ObjectFilter.IsAToken)),
    };

    internal static EffectDef.Sequence? Read(Phrase phrase)
    {
        var split = phrase.Text.IndexOf(Next, StringComparison.Ordinal);
        if (split < 0) return null;
        var session = Grammar.Engine.Start(phrase.Card);
        if (session.Read<EffectDef.PutCounters>(NodeKind.Effect, phrase with { Text = phrase.Text[..split] })
                is not { } counter
            || session.Read<EffectDef.GrantKeywords>(NodeKind.Effect,
                phrase with { Text = "it " + phrase.Text[(split + Next.Length)..] }) is not { } grant
            || session.Targets.Count != 0) return null;
        var result = new EffectDef.Sequence(Seq.Of<EffectDef>(counter, grant));
        return Render(result, session) == phrase.Text ? result : null;
    }

    internal static bool IsSequence(EffectDef effect) => Steps(effect) is not null;

    internal static string? Render(EffectDef effect, IRenderer renderer) =>
        Steps(effect) is { } steps
            ? renderer.Render(NodeKind.Effect, steps.Counter) + ". "
                + SliceInfo.Sentence(renderer.Render(NodeKind.Effect, steps.Grant))
            : null;

    private static (EffectDef.PutCounters Counter, EffectDef.GrantKeywords Grant)? Steps(EffectDef effect) =>
        effect is EffectDef.Sequence
        {
            Steps:
            [
                EffectDef.PutCounters { Who: Affected.TriggeringPermanent, Count: 1 } counter,
                EffectDef.GrantKeywords
                {
                    Who: Affected.TriggeringPermanent, Keywords: [{ Name: "Haste", Value: null }],
                } grant,
            ],
        } && counter.Counter == CounterType.PlusOnePlusOne && grant.Duration == DurationDef.UntilEndOfTurn
            ? (counter, grant) : null;
}
