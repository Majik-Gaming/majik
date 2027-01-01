using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    // Keep these spellings local to static clauses. An activation or intervening-if has its own
    // source lifetime and declaration questions (CR 400.7, 603.4, 611.3a).
    internal static ConditionDef? ReadCondition(string words, CardEntity? card)
    {
        switch (words)
        {
            case "during your turn":
            case "it's your turn":
                return new ConditionDef.YourTurn();
            case "during turns other than yours":
                return new ConditionDef.StaticStatus(StaticStatusKind.OtherTurn);
            case "you control a permanent of each color":
                return ObjectFilter.ColorsCounted.Colors
                    .Select(color => (ConditionDef)new ConditionDef.YouControl(ObjectFilter.Is(color)))
                    .Aggregate((left, right) => new ConditionDef.Joined(left, right, Either: false));
        }
        if (ConditionPhrases.Condition(words, card, asStaticBonus: true) is { } shared) return shared;

        var verb = words.IndexOf(" is ", StringComparison.Ordinal);
        string? status = null;
        if (words.StartsWith("it's ", StringComparison.Ordinal)) status = words[5..];
        if (words.StartsWith("it isn't ", StringComparison.Ordinal) && words[9..] == "attacking or blocking")
            return new ConditionDef.StaticStatus(StaticStatusKind.NeitherAttackingNorBlocking);
        if (verb > 0 && IsSource(words[..verb], card)) status = words[(verb + 4)..];
        switch (status)
        {
            case "attacking":
                return new ConditionDef.StaticStatus(StaticStatusKind.Attacking);
            case "untapped":
            case "tapped":
                return new ConditionDef.SourceTapState(new Affected.ThisObject("this creature"), status == "tapped");
            case "equipped":
            case "enchanted":
                return ConditionPhrases.Condition("it's " + status, card);
        }

        verb = words.IndexOf(" has ", StringComparison.Ordinal);
        if (verb <= 0 || !IsSource(words[..verb], card)) return null;
        var after = words[(verb + 5)..];
        const string counterEnding = " counter on it";
        if (after.Length > 2 + counterEnding.Length && after.StartsWith("a ", StringComparison.Ordinal)
            && after.EndsWith(counterEnding, StringComparison.Ordinal)
            && CounterWords.Of(after[2..^counterEnding.Length]) is { } counter
            && (counter.Kind == CounterWordKind.Size || counter.Counter == Majik.Core.Counters.CounterType.Shield))
            return new ConditionDef.SelfHasCounters(counter.Counter, 1);
        return ConditionPhrases.Condition("it" + words[verb..], card) as ConditionDef.SelfHasCounters;
    }

    private static bool IsSource(string words, CardEntity? card) =>
        words is "it" or "this creature" || SelfReference.IsWholeReference(words, card);
}
