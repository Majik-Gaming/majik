using System.Globalization;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>Read and write the noun and the continuation of an instruction that chooses cards for the hand.</summary>
internal static class HandSelectionWords
{
    private const string Card = " card";
    private const string Bound = " with mana value ";
    private const string AtMost = " or less";
    private const string Or = " or ";
    private const string Declined = ". If you don't, ";
    private const string Impossible = ". If you can't, ";

    internal static (CostSpellFilter Kind, CardNounStyle Style)? ReadNoun(string words)
    {
        var join = words.IndexOf(Card + Or, StringComparison.Ordinal);
        if (join >= 0 && ReadOne(words[..(join + Card.Length)], article: true) is { } left)
        {
            var right = words[(join + Card.Length + Or.Length)..];
            var article = right.StartsWith("a ", StringComparison.Ordinal) || right.StartsWith("an ", StringComparison.Ordinal);
            if (ReadOne(right, article) is { } kind)
                return (new CostSpellFilter.Either(left, kind, UsesAnd: false),
                    article ? CardNounStyle.RepeatedArticle : CardNounStyle.RepeatedNoun);
        }

        return words.EndsWith(Card, StringComparison.Ordinal) && CardKindPhrase.ReadTopNoun(words[..^Card.Length]) is { } shared
            && PrintNoun(shared, CardNounStyle.Shared) == words ? (shared, CardNounStyle.Shared) : null;
    }

    private static CostSpellFilter? ReadOne(string words, bool article)
    {
        var at = words.IndexOf(Card + Bound, StringComparison.Ordinal);
        var stem = at < 0 ? words : words[..(at + Card.Length)];
        if (!stem.EndsWith(Card, StringComparison.Ordinal)) return null;
        var bare = stem[..^Card.Length];
        var kind = article ? CardKindPhrase.Read(bare) : CostModifierFamily.ReadCardWords(bare);
        if (kind is null || kind is CostSpellFilter.Either) return null;
        if (at < 0) return kind;
        if (words.Length <= at + Card.Length + Bound.Length + AtMost.Length
            || !words.EndsWith(AtMost, StringComparison.Ordinal)) return null;
        var amount = words.AsSpan(at + Card.Length + Bound.Length, words.Length - at - Card.Length - Bound.Length - AtMost.Length);
        return int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && amount.SequenceEqual(DefinitionLiterals.Number(value))
            ? new CostSpellFilter.Both(kind, new CostSpellFilter.ManaValueAtMost(value)) : null;
    }

    internal static string PrintNoun(CostSpellFilter kind, CardNounStyle style) =>
        style != CardNounStyle.Shared && kind is CostSpellFilter.Either { UsesAnd: false } either
            ? PrintOne(either.Left, true) + Or + PrintOne(either.Right, style == CardNounStyle.RepeatedArticle)
            : CardKindPhrase.PrintWords(kind, EffectDef.TopTake.Optional) + Card;

    private static string PrintOne(CostSpellFilter filter, bool article)
    {
        var bound = "";
        if (filter is CostSpellFilter.Both { Left: var noun, Right: CostSpellFilter.ManaValueAtMost maximum })
        {
            filter = noun;
            bound = Bound + DefinitionLiterals.Number(maximum.Maximum) + AtMost;
        }
        return (article ? CardKindPhrase.Print(filter) : CardKindPhrase.PrintBare(filter)) + Card + bound;
    }

    internal static bool ReadTail(string tail, Phrase phrase, IGrammar grammar, out EffectDef? then,
        out EffectDef.HandSelectionCondition when)
    {
        when = EffectDef.HandSelectionCondition.Always;
        then = null;
        if (tail.Length == 0) return true;
        if (tail.StartsWith(Declined, StringComparison.Ordinal))
        {
            when = EffectDef.HandSelectionCondition.IfDeclined;
            then = grammar.Read<EffectDef.PutCounters>(NodeKind.Effect,
                phrase with { Text = tail[Declined.Length..], Referent = Referent.Source });
        }
        else if (tail.StartsWith(Impossible, StringComparison.Ordinal))
        {
            when = EffectDef.HandSelectionCondition.IfImpossible;
            var body = phrase with { Text = tail[Impossible.Length..] };
            then = body.Text.StartsWith("create ", StringComparison.Ordinal)
                ? grammar.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, body)
                : grammar.Read<EffectDef.Draw>(NodeKind.Effect, body);
        }
        else if (tail.StartsWith(". You gain ", StringComparison.Ordinal))
        {
            then = GainLifeEffectFamily.ReadFixed(SliceInfo.Lower(tail[2..]), grammar, optional: false);
        }
        return then is not null && SupportsTail(then, when);
    }

    internal static bool SupportsTail(EffectDef? then, EffectDef.HandSelectionCondition when) => when switch
    {
        EffectDef.HandSelectionCondition.Always => then is null or EffectDef.GainLife
            { Who: null, Amount: QuantityDef.Fixed { Value: > 0 and <= CountQuantityFamily.Largest } },
        EffectDef.HandSelectionCondition.IfDeclined => then is EffectDef.PutCounters
            { Who: Affected.ThisObject { PrintedReference: not null }, Count: 1 } put
            && put.Counter == CounterType.PlusOnePlusOne,
        EffectDef.HandSelectionCondition.IfImpossible => then is EffectDef.Draw
            { Count: QuantityDef.Fixed { Value: 1 }, NamesYou: false }
            or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 }, Creator: null, ExplicitYou: false,
                Investigate: false, Tapped: false },
        _ => false,
    };

    internal static string PrintTail(EffectDef? then, EffectDef.HandSelectionCondition when, IRenderer renderer)
    {
        if (then is null) return "";
        var words = renderer.Render(NodeKind.Effect, then);
        return when switch
        {
            EffectDef.HandSelectionCondition.IfDeclined => Declined + words,
            EffectDef.HandSelectionCondition.IfImpossible => Impossible + words,
            _ => ". " + char.ToUpperInvariant(words[0]) + words[1..],
        };
    }
}
