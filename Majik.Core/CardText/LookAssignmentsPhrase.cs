using System.Text.RegularExpressions;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using static Majik.Core.Definitions.EffectDef.AssignmentWording;
using static Majik.Core.Definitions.EffectDef.LookRemainder;

namespace Majik.Core.CardText;

internal static partial class LookAssignmentsPhrase
{
    private const string PaidManaWords = "the amount of mana spent to cast this spell";
    private const string DomainLabel = "Domain — ";
    private const string Bottom = " on the bottom of your library";
    private const string Graveyard = " into your graveyard";
    private const string AnyOrder = " in any order";
    private const string RandomOrder = " in a random order";

    [GeneratedRegex(@"^(?<domain>Domain — )?(?<verb>Look at|look at|Reveal) (?:(?:the top (?<top>\w+))|(?<from>twice X|that many) cards from the top) (?:(?(top)cards )of your library)(?:, where X is (?<where>[^.]+))?(?<join>\. Put |, then put |, put |\. You may reveal )(?<take>.+)$")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"^(?<up>up to )?(?<number>\w+)(?<reference> of them| of those cards| cards from among them)? into your hand(?<rest> and the (?:rest|other) .+|, and exile the rest)$")]
    private static partial Regex Unqualified();

    [GeneratedRegex(@"^(?<kind>.+) card from among them(?<hand> and put it)? into your hand(?<rest>\. Put the rest .+| and the rest into your graveyard)$")]
    private static partial Regex Qualified();

    internal static EffectDef.LookAssignments? Read(Phrase phrase) =>
        (phrase.Text.Contains(" onto the battlefield", StringComparison.Ordinal)
            ? TopBattlefieldPhrase.Read(SliceInfo.Sentence(phrase.Text), phrase.EventAmount) : null)
        ?? ReadLegacy(phrase)
        ?? (phrase.Text.Contains(" into your hand", StringComparison.Ordinal)
            && (phrase.Text.StartsWith("look at the top ", StringComparison.OrdinalIgnoreCase)
                || phrase.Text.StartsWith("reveal the top ", StringComparison.OrdinalIgnoreCase)
                || phrase.Text.StartsWith("choose ", StringComparison.OrdinalIgnoreCase))
            ? TopManyPhrase.Read(SliceInfo.Sentence(phrase.Text)) : null);

    private static EffectDef.LookAssignments? ReadLegacy(Phrase phrase)
    {
        if (!phrase.Text.Contains(" into your hand", StringComparison.Ordinal)
            || !phrase.Text.StartsWith("look at ", StringComparison.OrdinalIgnoreCase)
                && !phrase.Text.StartsWith("domain — ", StringComparison.OrdinalIgnoreCase)
                && !phrase.Text.StartsWith("reveal ", StringComparison.OrdinalIgnoreCase)) return null;
        var text = SliceInfo.Sentence(phrase.Text);
        var prefix = Prefix().Match(text);
        if (!prefix.Success || ReadCount(prefix, phrase.EventAmount) is not { } count) return null;

        var join = prefix.Groups["join"].Value;
        var reveals = prefix.Groups["verb"].Value == "Reveal";
        var upTo = join == ". You may reveal ";
        var take = prefix.Groups["take"].Value;
        var wording = join switch { ", then put " => Then, ", put " => Inline, _ => Default };
        var domain = prefix.Groups["domain"].Success;
        EffectDef.LookAssignments? effect;
        if (upTo || reveals)
        {
            var qualified = Qualified().Match(take);
            if (!qualified.Success || CardKindPhrase.Read(qualified.Groups["kind"].Value) is not { } kind
                || !CardKindPhrase.CanWrite(kind) || (count is QuantityDef.Fixed && upTo && !take.EndsWith(Graveyard, StringComparison.Ordinal)))
                return null;
            effect = new(count, new QuantityDef.Fixed(1), ReadRest(qualified.Groups["rest"].Value))
                { Kind = kind, Reveal = reveals, UpTo = upTo, Domain = domain };
        }
        else
        {
            var choice = Unqualified().Match(take);
            if (!choice.Success) return null;
            var number = choice.Groups["number"].Value;
            QuantityDef? keep = number == "X" ? new QuantityDef.X() : ReadNumber(number);
            if (keep is null) return null;
            wording |= choice.Groups["reference"].Value switch { " of those cards" => ThoseCards, "" => Bare, _ => Default };
            var rest = choice.Groups["rest"].Value;
            if (rest.StartsWith(" and the other ", StringComparison.Ordinal)) wording |= Other;
            effect = new(count, keep, ReadRest(rest))
                { Wording = wording, Domain = domain, UpTo = choice.Groups["up"].Success };
        }

        return Print(effect) == text ? effect : null;
    }

    internal static QuantityDef? ReadBattlefieldPrefix(string words, TriggerAmountKind amount)
    {
        var match = Prefix().Match(words + ". Put card");
        if (!match.Success) return null;
        return amount == TriggerAmountKind.Attackers && match.Groups["from"].Value == "that many"
            ? new QuantityDef.TriggeringEventAmount(amount) : ReadCount(match, amount);
    }

    private static QuantityDef? ReadCount(Match prefix, TriggerAmountKind amount)
    {
        var top = prefix.Groups["top"].Value;
        var where = prefix.Groups["where"].Value;
        if (top != "X" && where.Length != 0) return null;
        return top switch
        {
            "X" when where == PaidManaWords => new QuantityDef.CastManaSpent.Total(),
            "X" when where.StartsWith("twice the number of ", StringComparison.Ordinal)
                && CountQuantityFamily.Counted(where["twice the number of ".Length..], plural: true) is { } doubleCount =>
                new QuantityDef.Scaled(doubleCount, 2),
            "X" when where.StartsWith("the number of ", StringComparison.Ordinal) =>
                CountQuantityFamily.Counted(where["the number of ".Length..], plural: true),
            "X" when where.Length == 0 => new QuantityDef.X(),
            "" when prefix.Groups["from"].Value == "twice X" => new QuantityDef.Scaled(new QuantityDef.X(), 2),
            "" when amount == TriggerAmountKind.CombatDamage => new QuantityDef.TriggeringCombatDamage(),
            _ => ReadNumber(top),
        };
    }

    internal static QuantityDef.Fixed? ReadNumber(string words) =>
        words == "one" ? new(1) : CardCount.Read(words + " cards", extended: true) is { } count ? new(count) : null;

    private static EffectDef.LookRemainder ReadRest(string words) => words switch
    {
        " and the rest" + Graveyard or " and the other" + Graveyard or ". Put the rest" + Graveyard => ToGraveyard,
        " and the rest" + Bottom + AnyOrder or ". Put the rest" + Bottom + AnyOrder or " and the other" + Bottom => ChosenBottom,
        " and the rest" + Bottom + RandomOrder or ". Put the rest" + Bottom + RandomOrder => RandomBottom,
        ", and exile the rest" => Exile,
        _ => Stay,
    };

    internal static string? Print(EffectDef.LookAssignments effect)
    {
        if (effect.Destination == EffectDef.LookDestination.Battlefield) return TopBattlefieldPhrase.Print(effect);
        if (effect.Take != EffectDef.TopTake.Numbered) return TopManyPhrase.Print(effect);
        var top = TopWords(effect.Count);
        if (top is null || effect.Domain && effect.Count is not QuantityDef.InView { Expression: Quantity.BasicLandTypesOf }) return null;
        var prefix = effect.Reveal ? "Reveal " : effect.Domain ? DomainLabel + "Look at " : "Look at ";
        var other = effect.Wording.HasFlag(Other);
        if (other && (effect.Count is not QuantityDef.Fixed read || effect.Keep is not QuantityDef.Fixed kept
            || read.Value - kept.Value != 1 || effect.UpTo || effect.Remainder is not (ToGraveyard or ChosenBottom))) return null;
        var where = effect.Remainder switch
        {
            ToGraveyard => Graveyard,
            ChosenBottom => Bottom + (other ? "" : AnyOrder),
            RandomBottom => Bottom + RandomOrder,
            _ => null,
        };

        if (effect.Kind is { } kind)
        {
            if (where is null || !CardKindPhrase.CanWrite(kind) || effect.Keep is not QuantityDef.Fixed { Value: 1 }
                || effect.UpTo == effect.Reveal || effect.Wording != Default) return null;
            var noun = CardKindPhrase.Print(kind);
            return prefix + top + (effect.Reveal
                ? $". Put {noun} card from among them into your hand and the rest{where}"
                : $". You may reveal {noun} card from among them and put it into your hand. Put the rest{where}");
        }

        if (effect.Reveal || where is null && effect.Remainder != Exile) return null;
        var keep = effect.Keep?.XMultiplier == 1 ? "X" : Number(effect.Keep?.Printed);
        if (keep is null) return null;
        var reference = effect.Keep is QuantityDef.X ? " cards from among them" : effect.Wording.HasFlag(Bare) ? ""
            : effect.Wording.HasFlag(ThoseCards) ? " of those cards" : " of them";
        var join = effect.Wording.HasFlag(Then) ? ", then put " : effect.Wording.HasFlag(Inline) ? ", put " : ". Put ";
        var tail = effect.Remainder == Exile ? ", and exile the rest" : $" and the {(other ? "other" : "rest")}{where}";
        return prefix + top + join + (effect.UpTo ? "up to " : "") + keep + reference + " into your hand" + tail;
    }

    internal static string? TopWords(QuantityDef count)
    {
        if (Number(count.Printed) is { } number) return $"the top {number} cards of your library";
        if (count.XMultiplier == 1) return "the top X cards of your library";
        if (count.XMultiplier == 2) return "twice X cards from the top of your library";
        if (count is QuantityDef.CastManaSpent.Total) return $"the top X cards of your library, where X is {PaidManaWords}";
        if (count is QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.Attackers }) return "that many cards from the top of your library";
        if (count is QuantityDef.Scaled { Multiplier: 2 } scaled
            && CountQuantityFamily.CountedWords(scaled.Inner) is { } twice)
            return $"the top X cards of your library, where X is twice {twice}";
        return CountQuantityFamily.CountedWords(count) is { } noun
            ? $"the top X cards of your library, where X is {noun}" : null;
    }

    internal static string? Number(int? value) => value == 1 ? "one"
        : value is { } number ? CardCount.Words(number, extended: true)?[..^" cards".Length] : null;
}
