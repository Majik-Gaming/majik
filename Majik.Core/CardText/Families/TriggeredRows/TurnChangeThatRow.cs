using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "it" or "that creature gets ..." after an event about one other permanent (CR 603.2): that object, while it is still the
/// one that triggered (CR 400.7). It also reads the words no family of the grammar reads: the noun, and the plain verb after
/// "you may have" of any row of this kind.
/// </summary>
internal sealed partial class TurnChangeThatRow : TurnChangeInstructionRow
{
    internal override string Id => "turn-change-that";

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Object | base.Needs(effect);

    protected override bool Holds(TurnChange change) => change.Who is Affected.TriggeringPermanent;

    [GeneratedRegex(@"^(?<noun>that (?:creature|token|permanent|[A-Z][a-z]+)) (?=gets? |gains? )")]
    private static partial Regex Noun();

    // The first verb after the subject, as "you may have" prints it.
    [GeneratedRegex(@"(?<= )(?:get|gain)(?= )")]
    private static partial Regex PlainVerb();

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        var have = text.StartsWith("have ", StringComparison.Ordinal);
        if (have) text = text["have ".Length..];
        var noun = Noun().Match(text) is { Success: true } m && phrase.Referent == Referent.TriggeringPermanent
            ? m.Groups["noun"].Value : null;
        if (noun is not null) text = "it" + text[noun.Length..];
        if (!have && noun is null) return null;
        // One subject, one verb agreeing with it: a singular one is read with "gets", a plural one as printed.
        if (have && PlainVerb().Match(text) is { Success: true } verb)
        {
            var singular = text[..(verb.Index + verb.Length)] + "s" + text[(verb.Index + verb.Length)..];
            singular = singular.Replace(" and gain ", " and gains ", StringComparison.Ordinal);
            if (ReadChange(phrase, singular, session, noun) is { } one) return one;
        }
        return ReadChange(phrase, text, session, noun);
    }

    private static EffectDef? ReadChange(Phrase phrase, string text, Grammar.Session session, string? noun)
    {
        var read = session.Read<EffectDef>(NodeKind.Effect, new Phrase(text, phrase.Card, phrase.Referent));
        if (read is null || TurnChangeRows.Of(read) is not { } change) return null;
        if (noun is null) return read;
        return change.Who is Affected.TriggeringPermanent ? read.ChangeAbout(new Affected.TriggeringPermanent(noun)) : null;
    }
}
