using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using static Majik.Core.Definitions.EffectDef.BecomeForm.SizeWording;

namespace Majik.Core.CardText.Families;

internal sealed partial class BecomeFormRow
{
    private const string EqualTo = "equal to ";
    private const string BothValues = "power and toughness";
    private const string PossessedBody = "'s " + BothValues;

    [GeneratedRegex(@"\A(?<may>[Hh]ave )?(?:(?<self>.+?)'s base (?<field>power and toughness|power|toughness)|the base (?<field>power and toughness) of (?<target>.+?)) become(?<singular>s)? (?<amount>.+)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex SizeChange();

    // CR 608.2h: the amounts are read from the resolving source, event creature, or the legal target.
    private static EffectDef.BecomeForm? ReadSizeChange(string text, Phrase phrase, Grammar.Session session)
    {
        if (!text.Contains(" become", StringComparison.Ordinal) || SizeChange().Match(text) is not { Success: true } match)
            return null;
        var target = match.Groups["target"].Value;
        var optional = match.Groups["may"].Success;
        var who = ReadSubject(phrase, session, target.Length == 0 ? match.Groups["self"].Value : target);
        if (target.Length > 0 ? !optional || who is not Affected.Target
            : who is not (Affected.ThisObject or Affected.TriggeringPermanent)) return null;
        var field = match.Groups["field"].Value;
        var both = field == BothValues;
        if (match.Groups["singular"].Success != (!optional && !both)) return null;
        var amount = match.Groups["amount"].Value;
        QuantityDef? power = null;
        QuantityDef? toughness = null;
        if (amount.StartsWith(EqualTo, StringComparison.Ordinal))
        {
            var value = amount[EqualTo.Length..];
            if (both)
            {
                if (!value.EndsWith(PossessedBody, StringComparison.Ordinal)) return null;
                var owner = value[..^PossessedBody.Length];
                power = ObjectAmountWords.Read(owner + ObjectAmountWords.PowerSuffix, phrase.Card);
                toughness = ObjectAmountWords.Read(owner + ObjectAmountWords.ToughnessSuffix, phrase.Card);
            }
            else
            {
                var one = ObjectAmountWords.Read(value, phrase.Card)
                    ?? session.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = value });
                if (one is null && field == "power" && value.EndsWith(ObjectAmountWords.PowerSuffix, StringComparison.Ordinal)
                    && ReadSubject(phrase, session, value[..^ObjectAmountWords.PowerSuffix.Length]) is Affected.Target aim)
                    one = ObjectAmountWords.Read(ObjectAmountWords.ItsPower, phrase.Card, aim.Slot);
                if (field == "power") power = one;
                else toughness = one;
            }
        }
        else if (both && amount.IndexOf('/') is > 0 and var slash)
        {
            power = ReadNumber(amount.AsSpan(0, slash));
            toughness = ReadNumber(amount.AsSpan(slash + 1));
        }
        else if (field == "power") power = ReadNumber(amount);
        else toughness = ReadNumber(amount);
        if ((field != "toughness" && power is null) || (field != "power" && toughness is null) || who is null)
            return null;
        return new EffectDef.BecomeForm(who.SelfWords)
        {
            Subject = who is Affected.ThisObject ? null : who,
            Power = power,
            Toughness = toughness,
            SaysBaseSize = true,
            SizeSyntax = target.Length > 0 ? HaveTarget : optional ? HavePossessive : Possessive,
        };
    }

    private static string? SizeChangeWords(EffectDef.BecomeForm form, IRenderer renderer)
    {
        if (SubjectWords(form.Who, renderer) is not { } subject) return null;
        var both = form.Power is not null && form.Toughness is not null;
        var field = both ? BothValues : form.Power is not null ? "power" : "toughness";
        var p = PrintNumber(form.Power);
        var t = PrintNumber(form.Toughness);
        var value = both ? p is not null && t is not null ? p + "/" + t : SharedSizeWords(form)
            : (p ?? t) ?? SingleSizeWords(form, renderer);
        if (value is null) return null;
        var size = "base " + field;
        var words = form.SizeSyntax switch
        {
            HaveTarget => $"have the {size} of {subject} become",
            HavePossessive => $"have {subject}'s {size} become",
            _ => $"{subject}'s {size} {(both ? "become" : "becomes")}",
        };
        return (form.DurationFirst ? LeadingDuration : "") + words + " " + value
            + (form.Duration == DurationDef.UntilEndOfTurn && !form.DurationFirst ? EndsThisTurn : "");
    }

    private static string? SharedSizeWords(EffectDef.BecomeForm form)
    {
        if (form.Power is not { } power || form.Toughness is not { } toughness
            || ObjectAmountWords.Print(power) is not { } words || !words.EndsWith(ObjectAmountWords.PowerSuffix, StringComparison.Ordinal))
            return null;
        var owner = words[..^ObjectAmountWords.PowerSuffix.Length];
        return ObjectAmountWords.Print(toughness) == owner + ObjectAmountWords.ToughnessSuffix
            ? EqualTo + owner + PossessedBody : null;
    }

    private static string? SingleSizeWords(EffectDef.BecomeForm form, IRenderer renderer)
    {
        if (form.SizeTargetSlot is { } slot)
            return renderer.Target(slot) is { } target ? EqualTo + target.Description + ObjectAmountWords.PowerSuffix : null;
        if ((form.Power ?? form.Toughness) is not { } quantity) return null;
        var words = ObjectAmountWords.Print(quantity) ?? CountQuantityFamily.CountedWords(quantity);
        return words is not null ? EqualTo + words : null;
    }
}
