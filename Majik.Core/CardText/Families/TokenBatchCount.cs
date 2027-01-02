using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Splits a token recipe from the quantity fixed once before the batch enters (CR 107.3c, 608.2h, 701.7a).</summary>
internal static class TokenBatchCount
{
    internal const string WhereX = CountedSentence.WhereX;
    internal const string YouCreate = "you create ";
    private const string Prefix = "for each ";
    private const string Create = "create ";
    private const string NumberOf = "a number of ";
    private const string PrefixEnd = ", ";
    private const string Domain = "domain — ";
    private const string Converge = "converge — ";

    internal readonly record struct Slot(QuantityDef Count, CountedTokenWording? Wording = null, bool ExplicitYou = false);

    internal static bool Starts(string text)
    {
        var label = LabelOf(text);
        return Starts(text.AsSpan(label.Length));
    }

    private static bool Starts(ReadOnlySpan<char> text)
    {
        if (IsPrefix(text)) return true;
        var verb = VerbLength(text);
        if (verb == 0) return false;
        var body = text[verb..];
        return body.StartsWith("X ", StringComparison.Ordinal)
            || body.StartsWith(NumberOf, StringComparison.Ordinal)
            || body.Contains(CountedSentence.ForEach, StringComparison.Ordinal);
    }

    internal static bool IsPrefix(ReadOnlySpan<char> text) => text.StartsWith(Prefix, StringComparison.Ordinal)
        || text.StartsWith("For each ", StringComparison.Ordinal);

    private static int VerbLength(ReadOnlySpan<char> text) =>
        text.StartsWith(Create, StringComparison.Ordinal) || text.StartsWith("Create ", StringComparison.Ordinal) ? Create.Length
        : text.StartsWith(YouCreate, StringComparison.Ordinal) || text.StartsWith("You create ", StringComparison.Ordinal) ? YouCreate.Length
        : 0;

    internal static Slot? Read(ref string text, Phrase phrase, IGrammar grammar)
    {
        if (!phrase.ReadsTokenBatchAmount || !Starts(text)) return null;
        var before = IsPrefix(text);
        var body = text;
        if (before)
        {
            var comma = text.IndexOf(PrefixEnd, Prefix.Length, StringComparison.Ordinal);
            if (comma < 0) return null;
            body = text[(comma + PrefixEnd.Length)..] + CountedSentence.ForEach + text[Prefix.Length..comma];
        }
        var verb = VerbLength(body);
        if (verb == 0) return null;
        var explicitYou = verb == YouCreate.Length;
        if (explicitYou) body = body["you ".Length..];
        var operand = body.AsSpan(Create.Length);

        if (!before && operand.StartsWith("X ", StringComparison.Ordinal))
        {
            if (CountedSentence.IndexOutsideQuotes(body, WhereX) < 0)
            {
                text = body;
                return new(QuantityDef.AnnouncedX, ExplicitYou: explicitYou);
            }
            if (CountedSentence.ReadWhereX(phrase with { Text = body }, grammar, bindsObjectAmount: true) is not { } defined
                || !CanRead(defined.Amount, phrase)) return null;
            text = defined.Head;
            return new(defined.Amount, ExplicitYou: explicitYou);
        }

        if (!before && operand.StartsWith(NumberOf, StringComparison.Ordinal))
        {
            if (CountedSentence.ReadEqualTo(phrase with { Text = body }, grammar, unit: null, bindsObjectAmount: true) is not { } equal
                || !CanRead(equal.Amount, phrase) || !CanWrite(equal.Amount, CountedTokenWording.EqualTo)) return null;
            text = equal.Body[..Create.Length] + "X " + equal.Body[(Create.Length + NumberOf.Length)..];
            return new(equal.Amount, CountedTokenWording.EqualTo, explicitYou);
        }

        var space = operand.IndexOf(' ');
        if (space < 0) return null;
        var number = operand[..space].ToString();
        var multiplier = number is "a" or "an" ? 1 : LineText.NumberOf(number);
        if (multiplier <= 0
            || CountedSentence.ReadForEach(phrase with { Text = body }, grammar, multiplier: multiplier) is not { } each
            || !CanRead(each.Amount, phrase))
            return null;
        text = each.Body;
        return new(each.Amount, before ? CountedTokenWording.ForEachBefore : CountedTokenWording.ForEachAfter, explicitYou);
    }

    internal static string? CountedWords(QuantityDef count) => count switch
    {
        QuantityDef.SacrificedPower or QuantityDef.SacrificedManaValue { Creature: true }
            or QuantityDef.TargetPermanentManaValue or QuantityDef.TargetSpellManaValue
            => ObjectAmountWords.Print(count),
        _ => CountQuantityFamily.CountedWords(count),
    };

    private static bool CanRead(QuantityDef count, Phrase phrase) =>
        (!count.NeedsCastValues || phrase.ReadsTokenSpellPayment)
        && CountedWords(count) is not null;

    private static ReadOnlySpan<char> LabelOf(ReadOnlySpan<char> text) =>
        text.StartsWith(Domain, StringComparison.OrdinalIgnoreCase) ? Domain
        : text.StartsWith(Converge, StringComparison.OrdinalIgnoreCase) ? Converge : "";

    internal static TokenBatchLabel? ReadLabel(ref string text, Phrase phrase)
    {
        if (!phrase.ReadsTokenSpellPayment) return null;
        var label = LabelOf(text);
        if (label.IsEmpty) return null;
        text = SliceInfo.Lower(text[label.Length..]);
        return label.SequenceEqual(Domain) ? TokenBatchLabel.Domain : TokenBatchLabel.Converge;
    }

    internal static bool CanWriteLabel(QuantityDef count, TokenBatchLabel? label) => label switch
    {
        null => true,
        TokenBatchLabel.Domain => count is QuantityDef.Scaled { Inner: QuantityDef.InView { Expression: Layers.Quantity.BasicLandTypesOf } },
        TokenBatchLabel.Converge => count is QuantityDef.Scaled { Inner: QuantityDef.CastManaSpent.Colors },
        _ => false,
    };

    internal static string WriteLabel(string batch, TokenBatchLabel? label) => label switch
    {
        TokenBatchLabel.Domain => Domain + SliceInfo.Sentence(batch),
        TokenBatchLabel.Converge => Converge + SliceInfo.Sentence(batch),
        _ => batch,
    };

    internal static bool CanWrite(QuantityDef count, CountedTokenWording wording) => wording switch
    {
        CountedTokenWording.EqualTo => count is not QuantityDef.Scaled && CountedWords(count) is not null,
        CountedTokenWording.ForEachBefore or CountedTokenWording.ForEachAfter =>
            count is QuantityDef.Scaled { Multiplier: >= 1 and <= 10 } && CountedWords(count) is not null,
        _ => false,
    };

    internal static int? PrintedMultiplier(QuantityDef? count, CountedTokenWording? wording) =>
        wording is CountedTokenWording.ForEachBefore or CountedTokenWording.ForEachAfter && count is QuantityDef.Scaled each
            ? each.Multiplier : null;

    internal static string Write(string batch, QuantityDef count, CountedTokenWording wording, IRenderer renderer)
    {
        if (wording == CountedTokenWording.EqualTo)
        {
            var verb = VerbLength(batch);
            return CountedSentence.Insert(batch.Insert(verb, NumberOf), count, CountedSentence.Placement.EqualToAfterInstruction, renderer);
        }
        if (wording == CountedTokenWording.ForEachAfter)
            return CountedSentence.Insert(batch, count, CountedSentence.Placement.AfterInstruction, renderer);
        return Prefix + ((QuantityDef.Scaled)count).Inner.CountedNoun(plural: false) + PrefixEnd + batch;
    }

    internal static bool IsVariable(QuantityDef count) => count is QuantityDef.X || CountedWords(count) is not null;

    internal static bool IsVariableCreation(EffectDef effect) => effect.IsVariableTokenBatch;
}
