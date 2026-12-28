using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.12, 701.9. The discard and its qualifying words belong to the creator; the
/// instruction after the comma belongs to the separate trigger and declares its own targets.</summary>
internal static class DiscardReflexiveRow
{
    internal const string Start = "When you discard ";
    private const string Join = " this way, ";
    private static readonly ObjectFilter Nonland = !ObjectFilter.Is(CardType.Land);

    internal static EffectDef.WhenYouDo? Read(string text, EffectDef.Discard action)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var join = text.IndexOf(Join, Start.Length, StringComparison.Ordinal);
        if (join < 0) return null;
        var words = text[Start.Length..join];
        var kind = words == "a nonland card" ? Nonland : DiscardKind.Read(words);
        if (kind is null && words != "a card") return null;
        var body = text[(join + Join.Length)..^1];
        var session = Grammar.Engine.Start();
        if (PutCountersEffectFamily.ReadReflexive(new Phrase(body), session) is not { } effect
            || session.Targets is not [var target]) return null;
        var trigger = new TriggeredAbilityDef(new TriggerDef.Reflexive(), effect, Seq.Of(target));
        var result = new EffectDef.WhenYouDo(action, new ActionResultCondition(kind), trigger);
        return Print(result) == text ? result : null;
    }

    internal static string? Print(EffectDef.WhenYouDo node)
    {
        if (node is not
            {
                Action: EffectDef.Discard { Count: 1, UnlessKind: null },
                Then: { Effect: EffectDef.PutCounters { Who: Affected.Target { Slot: 0, Distributive: false } } put,
                    Targets: [var target] },
            } || !PutCountersEffectFamily.IsNamedCounterTarget(target with { Min = 1 })
              || PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: true) is not { } counters)
            return null;
        // The counter effect grammar already checked this selector. Print from its own typed words.
        var words = node.Condition.CardKind switch
        {
            null => "a card",
            var kind when kind == Nonland => "a nonland card",
            var kind => DiscardKind.Words(kind),
        };
        return words is null ? null : $"{Start}{words}{Join}put {counters} on {TargetPhraseFamily.Print(target)}.";
    }
}
