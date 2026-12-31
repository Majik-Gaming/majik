using System.Text.RegularExpressions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using static Majik.Core.Definitions.EffectDef;
using static Majik.Core.Definitions.EffectDef.LookRemainder;
using static Majik.Core.Definitions.EffectDef.TopTake;

namespace Majik.Core.CardText;

/// <summary>The take and remainder clauses of a bounded library look or reveal (CR 401.4, 609.3, 701.20).</summary>
internal static partial class TopManyPhrase
{
    [GeneratedRegex(@"^(?:Choose (?<choice>[^.]+)\. )?(?<show>Look at|Reveal) the top (?<count>\w+) cards of your library\. (?<verb>Put|You may put|You may reveal) (?<take>.+?)(?: and put (?<pointer>it|them|those cards|the revealed cards))? into your hand(?<join> and the rest|\. Put the rest)(?<revealed> of the revealed cards)? (?<rest>into your graveyard|on the bottom of your library in (?:any order|a random order))$")]
    private static partial Regex Sentence();

    [GeneratedRegex(@"^(?<noun>.+?) cards?(?: with (?<measure>power|mana value) (?<max>\d+) or less)?$")]
    private static partial Regex CardNoun();

    internal static LookAssignments? Read(string text)
    {
        var match = Sentence().Match(text);
        if (!match.Success) return null;
        string Part(string name) => match.Groups[name].Value;
        var count = Part("count") == "X" ? (QuantityDef)new QuantityDef.X() : LookAssignmentsPhrase.ReadNumber(Part("count"));
        if (count is null) return null;
        var reveals = Part("show") == "Reveal";
        if (reveals == (Part("verb") == "You may reveal")) return null;
        var take = Part("take");
        var rest = Part("rest") switch
        {
            "into your graveyard" => ToGraveyard,
            "on the bottom of your library in any order" => ChosenBottom,
            _ => RandomBottom,
        };
        var mode = take.StartsWith("all ", StringComparison.Ordinal) ? All
            : take.StartsWith("any number of ", StringComparison.Ordinal) ? Any
            : take.StartsWith("up to ", StringComparison.Ordinal) ? Capped
            : take.Contains(" card and/or ", StringComparison.Ordinal) || take.Contains(", and/or ", StringComparison.Ordinal) ? Slots
            : Optional;
        if (mode is not All && !take.EndsWith(" from among them", StringComparison.Ordinal)) return null;
        if (mode == All && Part("verb") != "Put" || mode == Optional && Part("verb") == "Put") return null;
        var keep = 1;
        CostSpellFilter? kind = null;
        Seq<CostSpellFilter> kinds = default;
        int? power = null;
        int? manaValue = null;
        if (Part("choice") is { Length: > 0 } choice)
        {
            if (mode != All || take != "all cards of the chosen type revealed this way"
                || CardKindPhrase.ReadWords(choice) is not CostSpellFilter.Either
                    { Left: CostSpellFilter.Type, Right: CostSpellFilter.Type } pair) return null;
            mode = ChosenKind;
            kinds = Seq.Of(pair.Left, pair.Right);
        }
        else if (mode == Slots)
        {
            var nouns = take[..^" from among them".Length].Replace(", and/or ", ", ", StringComparison.Ordinal)
                .Replace(" and/or ", ", ", StringComparison.Ordinal).Split(", ");
            var filters = nouns.Select(noun => noun.EndsWith(" card", StringComparison.Ordinal)
                ? CardKindPhrase.Read(noun[..^" card".Length]) : null).ToArray();
            if (filters.Length > 4 || filters.Any(filter => filter is null) || filters.Distinct().Count() != filters.Length) return null;
            kinds = new Seq<CostSpellFilter>(filters.OfType<CostSpellFilter>());
            keep = kinds.Count;
        }
        else
        {
            var noun = mode switch
            {
                All when take.EndsWith(" revealed this way", StringComparison.Ordinal) => take[4..^" revealed this way".Length],
                All when take.EndsWith(" from among them", StringComparison.Ordinal) => take[4..^" from among them".Length],
                Any => take["any number of ".Length..^" from among them".Length],
                Capped => take["up to ".Length..^" from among them".Length],
                Optional => take[..^" from among them".Length],
                _ => "",
            };
            if (mode == Capped)
            {
                var space = noun.IndexOf(' ');
                if (space < 0 || LookAssignmentsPhrase.ReadNumber(noun[..space]) is not { Value: var maximum }) return null;
                keep = maximum;
                noun = noun[(space + 1)..];
            }
            var card = CardNoun().Match(noun);
            if (!card.Success) return null;
            var words = card.Groups["noun"].Value;
            kind = mode == Optional ? CardKindPhrase.ReadTopNoun(words) : CardKindPhrase.ReadWords(words);
            if (kind is null || card.Groups["max"].Success && !int.TryParse(card.Groups["max"].Value, out _)) return null;
            if (int.TryParse(card.Groups["max"].Value, out var bound))
            {
                if (card.Groups["measure"].Value == "power") power = bound;
                else manaValue = bound;
            }
        }

        if (mode == Optional && power is null && manaValue is null && LookAndTakePhrase.Read(text) is not null) return null;
        var limit = mode is All or Any or ChosenKind ? null : new QuantityDef.Fixed(keep);
        var effect = new LookAssignments(count, limit, rest)
        {
            Reveal = reveals, Kind = kind, Take = mode, Kinds = kinds, MaximumPower = power, MaximumManaValue = manaValue,
            UpTo = Part("verb") == "You may put",
            SeparateRemainder = Part("join").StartsWith('.'), RevealedRemainder = match.Groups["revealed"].Success,
            FromAmong = mode == All && take.EndsWith(" from among them", StringComparison.Ordinal),
            HandReference = Part("pointer") switch
            {
                "them" => TopHandReference.Them, "those cards" => TopHandReference.ThoseCards,
                "the revealed cards" => TopHandReference.RevealedCards, _ => TopHandReference.It,
            },
        };
        return Print(effect) == text ? effect : null;
    }

    internal static string? Print(LookAssignments effect)
    {
        var top = LookAssignmentsPhrase.TopWords(effect.Count);
        if (top is null || effect.Take == Numbered) return null;
        var rest = effect.Remainder switch
        {
            ToGraveyard => "into your graveyard",
            ChosenBottom => "on the bottom of your library in any order",
            RandomBottom => "on the bottom of your library in a random order",
            _ => null,
        };
        if (rest is null) return null;
        var kind = effect.Kind;
        var noun = kind is null ? "" : CardKindPhrase.PrintWords(kind, effect.Take);
        var bound = effect.MaximumPower is { } power ? $" with power {power} or less"
            : effect.MaximumManaValue is { } mv ? $" with mana value {mv} or less" : "";
        var slots = effect.Kinds.Select(k => CardKindPhrase.Print(k) + " card").ToArray();
        var take = effect.Take switch
        {
            ChosenKind when slots.Length == 2 => "all cards of the chosen type revealed this way",
            All => $"all {noun} cards{bound} {(effect.FromAmong ? "from among them" : "revealed this way")}",
            Any => $"any number of {noun} cards{bound} from among them",
            Capped when LookAssignmentsPhrase.Number(effect.Keep?.Printed) is { } keep =>
                $"up to {keep} {noun} cards{bound} from among them",
            Slots when slots.Length == 2 => $"{slots[0]} and/or {slots[1]} from among them",
            Slots when slots.Length > 2 => $"{string.Join(", ", slots[..^1])}, and/or {slots[^1]} from among them",
            Optional => $"{noun} card{bound} from among them",
            _ => null,
        };
        if (take is null) return null;
        var choice = effect.Take == ChosenKind && effect.Kinds is { Count: 2 } kinds
            ? $"Choose {CardKindPhrase.PrintBare(kinds[0])} or {CardKindPhrase.PrintBare(kinds[1])}. " : "";
        var optionalPut = effect.UpTo;
        var verb = !effect.Reveal ? "You may reveal " : optionalPut ? "You may put " : "Put ";
        var pointer = effect.HandReference switch
        {
            TopHandReference.Them => "them", TopHandReference.ThoseCards => "those cards",
            TopHandReference.RevealedCards => "the revealed cards", _ => "it",
        };
        var put = effect.Reveal ? "" : $" and put {pointer}";
        var join = effect.SeparateRemainder ? ". Put the rest" : " and the rest";
        var complement = effect.RevealedRemainder ? " of the revealed cards" : "";
        return $"{choice}{(effect.Reveal ? "Reveal" : "Look at")} {top}. {verb}{take}{put} into your hand{join}{complement} {rest}";
    }
}
