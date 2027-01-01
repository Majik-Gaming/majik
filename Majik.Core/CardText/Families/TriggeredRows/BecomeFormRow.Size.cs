using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

internal sealed partial class BecomeFormRow
{
    private const string SizeWords = "base power and toughness ";
    private const string EndOfTurn = "until end of turn";
    private const string EndsThisTurn = " " + EndOfTurn;
    private const string LeadingDuration = EndOfTurn + ", ";
    private const string UntilNextTurn = "until your next turn";
    private const string Exclusion = " other than this creature";
    private const string Loss = "loses all abilities";
    private const string TrailingLoss = ", " + Loss + ",";
    private const string AddsTypes = " in addition to its other types";

    // The old temporary type form still has its own proof partition. Fixed sizing and explicitly based forms
    // share this clause across a spell, trigger, activation and the steps of a spell (CR 608.2c, 613.4b).
    private static bool Modern(EffectDef.BecomeForm form) => form.Power is not null && form.Toughness is not null
        && (form.Subject is not null || form.SaysBaseSize || form.Type is null && form.Subtypes.Count == 0);

    [GeneratedRegex(@"\A(?<subject>.+?) (?:(?<lose>loses all abilities and )?(?:(?<have>has|have)|becomes (?<form>an? .+?) with)) base power and toughness (?<p>-?[0-9]+|X)/(?<t>-?[0-9]+|X)(?<rest>.*)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex BasedForm();

    internal static EffectDef.BecomeForm? ReadModern(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.Contains(SizeWords, StringComparison.Ordinal)) return null;
        var nextTurn = text.StartsWith(UntilNextTurn + ", ", StringComparison.OrdinalIgnoreCase);
        var durationFirst = nextTurn || text.StartsWith(LeadingDuration, StringComparison.OrdinalIgnoreCase);
        if (durationFirst) text = text[(nextTurn ? UntilNextTurn.Length + 2 : LeadingDuration.Length)..];
        var durationLast = text.EndsWith(EndsThisTurn, StringComparison.Ordinal);
        if (durationLast) text = text[..^EndsThisTurn.Length];
        if (durationFirst && durationLast || BasedForm().Match(text) is not { Success: true } match) return null;
        var loss = match.Groups["lose"].Success;
        var tail = match.Groups["rest"].Value;
        var lossAfterSize = tail.StartsWith(TrailingLoss, StringComparison.Ordinal);
        if (lossAfterSize) tail = tail[TrailingLoss.Length..];
        var addsTypes = tail == AddsTypes;
        if (addsTypes) tail = "";
        var repeat = tail.StartsWith(EndsThisTurn + " and gains ", StringComparison.Ordinal);
        var grants = repeat ? tail[(EndsThisTurn.Length + " and gains ".Length)..]
            : tail.StartsWith(" and gains ", StringComparison.Ordinal) ? tail[" and gains ".Length..] : null;
        if (tail.Length > 0 && grants is null || repeat && (!durationLast || durationFirst)) return null;
        var keywords = grants is null ? default(Seq<string>) : ReadKeywords(grants, phrase, session);
        if (grants is not null && keywords.Count == 0) return null;
        if (ReadNumber(match.Groups["p"].ValueSpan) is not { } p
            || ReadNumber(match.Groups["t"].ValueSpan) is not { } t) return null;
        var subject = match.Groups["subject"].Value;
        var excludesSource = subject.EndsWith(Exclusion, StringComparison.Ordinal);
        var noun = excludesSource ? "another " + SliceInfo.Lower(subject[..^Exclusion.Length]) : subject;
        var who = ReadSubject(phrase, session, noun);
        if (who is not (Affected.ThisObject or Affected.Target or Affected.Each or Affected.ControlledByTarget or Affected.TriggeringPermanent))
            return null;
        var shape = match.Groups["form"].Value;
        if (shape.Length == 0 && match.Groups["have"].Value != Have(who))
            return null;
        var hasDuration = durationFirst || durationLast;
        if (!hasDuration && shape.Length == 0) return null;
        var form = new EffectDef.BecomeForm(who.SelfWords)
        {
            Subject = who is Affected.ThisObject ? null : who,
            Power = p,
            Toughness = t,
            Duration = nextTurn ? DurationDef.UntilYourNextTurn : hasDuration ? DurationDef.UntilEndOfTurn : null,
            DurationFirst = durationFirst,
            LosesAbilities = loss || lossAfterSize,
            LossAfterSize = lossAfterSize,
            AddsTypes = addsTypes,
            Keywords = keywords,
            RepeatsDuration = repeat,
            ExcludesSourceAfterTarget = excludesSource,
            SaysBaseSize = true,
        };
        if (loss && lossAfterSize || addsTypes && shape.Length == 0) return null;
        if (shape.Length > 0)
        {
            if (ReadType(shape, form) is not { } read || who is Affected.ThisObject && read.ArtifactCreature) return null;
            form = read;
        }
        var printed = ModernWords(form, session);
        return printed == phrase.Text || printed is not null && SliceInfo.Sentence(printed) == phrase.Text ? form : null;
    }

    private static Affected? ReadSubject(Phrase phrase, Grammar.Session session, string noun)
    {
        var words = SliceInfo.Lower(noun);
        if (words.EndsWith(" target player controls", StringComparison.Ordinal))
        {
            var group = words.StartsWith("each ", StringComparison.Ordinal) ? words : "all " + words;
            return TapEffectFamily.ReadGroup(phrase with { Text = "tap " + group }, session)?.Who;
        }
        return EffectPhrases.Subject(session, phrase, noun)
            ?? (words == "creatures your opponents control"
                ? AffectedGroupFamily.ReadSweepGroup("all " + words, phrase.Card) : null);
    }

    private static string? SubjectWords(Affected who, IRenderer renderer)
    {
        if (who is Affected.ControlledByTarget controlled)
        {
            if (TapEffectFamily.GroupWords(controlled, renderer.Target) is not { } words) return null;
            return words.StartsWith("tap all ", StringComparison.Ordinal) ? words[8..] : words[4..];
        }
        if (who is Affected.Each each
            && AffectedGroupFamily.PrintSweepGroup(each) == "all creatures your opponents control")
            return "creatures your opponents control";
        return who.InstructionWords(renderer);
    }

    private static Seq<string> ReadKeywords(string words, Phrase phrase, IGrammar grammar) =>
        EffectPhrases.Keywords(grammar, phrase, words) is { } keywords
            && keywords.All(keyword => GrantedKeywordFamily.IsPlain(SliceInfo.Lower(keyword.Name)))
            ? Seq.Of(keywords.Select(keyword => SliceInfo.Sentence(keyword.Name)).ToArray()) : default;

    private static QuantityDef? ReadNumber(ReadOnlySpan<char> text) =>
        text.SequenceEqual("X") ? QuantityDef.AnnouncedX
        : int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? QuantityDef.Of(number) : null;

    private static string? PrintNumber(QuantityDef? amount) => amount?.Printed is { } value
        ? DefinitionLiterals.Number(value) : amount == QuantityDef.AnnouncedX ? "X" : null;

    private static EffectDef.BecomeForm? ReadType(string text, EffectDef.BecomeForm form)
    {
        var article = text.StartsWith("an ", StringComparison.Ordinal) ? 3 : 2;
        var words = text[article..];
        const string artifact = "artifact creature";
        var isArtifact = words.EndsWith(artifact, StringComparison.Ordinal);
        var replacesType = !isArtifact && words.EndsWith(Creature, StringComparison.Ordinal);
        if (isArtifact) words = words[..^artifact.Length].TrimEnd();
        if (replacesType) words = words[..^Creature.Length];
        List<ManaColor> colors = [];
        List<CardSubtype> types = [];
        while (words.IndexOf(' ') is var space && space > 0 && ReadColor(words[..space]) is { } color)
        {
            colors.Add(color);
            words = words[(space + 1)..];
            if (words.StartsWith("and ", StringComparison.Ordinal)) words = words[4..];
        }
        foreach (var word in CreatureTypes.Subtypes(words))
        {
            if (CreatureTypes.ToSubtype(word) is not { } subtype || !CreatureTypes.IsCreatureType(subtype)) return null;
            types.Add(subtype);
        }
        if (!isArtifact && types.Count == 0) return null;
        return form with { Type = replacesType ? CardType.Creature : null, ArtifactCreature = isArtifact,
            Subtypes = Seq.Of(types.ToArray()), Colors = Seq.Of(colors.ToArray()) };
    }

    private static ManaColor? ReadColor(string word) => word switch
    {
        "white" => ManaColor.White,
        "blue" => ManaColor.Blue,
        "black" => ManaColor.Black,
        "red" => ManaColor.Red,
        "green" => ManaColor.Green,
        _ => null,
    };

    private static string Have(Affected who) =>
        who is Affected.Each { Distributive: false } or Affected.Target { Distributive: true }
            or Affected.ControlledByTarget { Group.Distributive: false } ? "have" : "has";

    internal static string? ModernWords(EffectDef.BecomeForm form, IRenderer renderer)
    {
        if (PrintNumber(form.Power) is not { } p || PrintNumber(form.Toughness) is not { } t) return null;
        var who = form.Who;
        if (SubjectWords(who, renderer) is not { } subject) return null;
        if (form.ExcludesSourceAfterTarget && subject.StartsWith("another ", StringComparison.Ordinal))
            subject = subject["another ".Length..] + Exclusion;
        var prefix = !form.DurationFirst ? "" : form.Duration == DurationDef.UntilYourNextTurn
            ? UntilNextTurn + ", " : LeadingDuration;
        var suffix = form.EndsThisTurn && !form.DurationFirst ? EndsThisTurn : "";
        var loss = form.LosesAbilities && !form.LossAfterSize ? Loss + " and " : "";
        var change = Have(who);
        if (form.ArtifactCreature || form.Subtypes.Count > 0)
        {
            var colors = string.Join(" and ", form.Colors.Select(color => color.ToString().ToLowerInvariant()));
            var types = form.Subtypes.Select(SubtypeNames.Printed);
            var cardTypes = form.ArtifactCreature ? new[] { "artifact creature" }
                : form.Type == CardType.Creature ? ["creature"] : [];
            var noun = (colors.Length == 0 ? "" : colors + " ") + string.Join(' ', types.Concat(cardTypes));
            change = $"becomes {SliceInfo.Article(noun)} {noun} with";
        }
        var keywords = form.Keywords.Count > 0
            ? " and gains " + EffectPhrases.KeywordList(renderer, Seq.Of(form.Keywords.Select(keyword => new AbilityDef.Keyword(keyword)).ToArray()))
            : "";
        var after = form.LossAfterSize ? TrailingLoss : form.AddsTypes ? AddsTypes : "";
        return $"{prefix}{subject} {loss}{change} {SizeWords}{p}/{t}{(form.RepeatsDuration ? EndsThisTurn : "")}{after}{keywords}{suffix}";
    }
}
