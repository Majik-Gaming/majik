using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

internal sealed partial class BecomeFormRow
{
    private const string SizeWords = "base power and toughness ";
    private const string PowerWords = "base power ";
    private const string ToughnessWords = "base toughness ";
    private const string EndOfTurn = "until end of turn";
    private const string EndsThisTurn = " " + EndOfTurn;
    private const string LeadingDuration = EndOfTurn + ", ";
    private const string UntilNextTurn = "until your next turn";
    private const string Exclusion = " other than this creature";
    private const string Loss = "loses all abilities";
    private const string TrailingLoss = ", " + Loss + ",";
    private const string AddsTypes = " in addition to its other types";
    private const string LoseAndBecome = " " + Loss + ", becomes ";
    private const string AndSetSize = ", and has base ";
    private const string Bound = " for as long as ";
    private const string Unblockable = " and can't be blocked this turn";
    private const string GainAllCreatureTypes = " and gain all creature types";
    private const string GainsAllCreatureTypes = ", gains all creature types, and gains ";
    private const string YourCreatures = "creatures you control";
    private const string OpponentsCreatures = "creatures your opponents control";

    // The old temporary type form still has its own proof partition. Fixed sizing and explicitly based forms
    // share this clause across a spell, trigger, activation and the steps of a spell (CR 608.2c, 613.4b).
    private static bool Modern(EffectDef.BecomeForm form) => (form.Power is not null || form.Toughness is not null)
        && (form.Subject is not null || form.SaysBaseSize || form.Type is null && form.Subtypes.Count == 0);

    private static bool HasSizeWords(ReadOnlySpan<char> words) => words.Contains(PowerWords, StringComparison.Ordinal)
        || words.Contains(ToughnessWords, StringComparison.Ordinal);

    [GeneratedRegex(@"\A(?<subject>.+?) (?:(?<lose>loses all abilities and )?(?:(?<have>has|have)|becomes (?<form>an? .+?) with)) (?:base power and toughness (?<p>-?[0-9]+|X)/(?<t>-?[0-9]+|X)|base power (?<p>-?[0-9]+|X)(?:(?<choice> or base toughness )(?<t>-?[0-9]+))?|base toughness (?<t>-?[0-9]+|X))(?<rest>.*)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex BasedForm();

    internal static EffectDef.BecomeForm? ReadModern(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!HasSizeWords(text)) return null;
        var nextTurn = text.StartsWith(UntilNextTurn + ", ", StringComparison.OrdinalIgnoreCase);
        var durationFirst = nextTurn || text.StartsWith(LeadingDuration, StringComparison.OrdinalIgnoreCase);
        if (durationFirst) text = text[(nextTurn ? UntilNextTurn.Length + 2 : LeadingDuration.Length)..];
        var cannotBeBlocked = text.EndsWith(EndsThisTurn + Unblockable, StringComparison.Ordinal);
        if (cannotBeBlocked) text = text[..^Unblockable.Length];
        var boundAt = text.IndexOf(Bound, StringComparison.Ordinal);
        DurationDef.Conditional? bound = null;
        if (boundAt >= 0)
        {
            bound = session.Read<DurationDef.Conditional>(NodeKind.Duration, phrase with { Text = text[(boundAt + 1)..] });
            if (durationFirst || bound is null) return null;
            text = text[..boundAt];
        }
        var durationLast = text.EndsWith(EndsThisTurn, StringComparison.Ordinal);
        if (durationLast) text = text[..^EndsThisTurn.Length];
        string? addedShape = null;
        if (text.IndexOf(LoseAndBecome, StringComparison.Ordinal) is > 0 and var loseAt
            && text.IndexOf(AddsTypes + AndSetSize, loseAt, StringComparison.Ordinal) is > 0 and var becomesAt)
        {
            addedShape = text[(loseAt + LoseAndBecome.Length)..becomesAt];
            text = text[..loseAt] + " " + Loss + " and has base " + text[(becomesAt + AddsTypes.Length + AndSetSize.Length)..];
        }
        string? leadingGrant = null;
        if (text.IndexOf(" gains ", StringComparison.Ordinal) is > 0 and var leading
            && text.IndexOf(" and has base ", leading, StringComparison.Ordinal) is > 0 and var sizeAt)
        {
            const string gains = " gains ";
            leadingGrant = text[(leading + gains.Length)..sizeAt];
            text = text[..leading] + text[(sizeAt + " and".Length)..];
        }
        if (durationFirst && durationLast) return null;
        if (BasedForm().Match(text) is not { Success: true } match)
        {
            var size = ReadSizeChange(text, phrase, session);
            return size is null || bound is not null || nextTurn || leadingGrant is not null || cannotBeBlocked
                ? null : RoundTrip(size with
                {
                    Duration = durationFirst || durationLast ? DurationDef.UntilEndOfTurn : null,
                    DurationFirst = durationFirst,
                }, phrase, session);
        }
        var loss = match.Groups["lose"].Success;
        var tail = match.Groups["rest"].Value;
        var gainsTypes = tail.StartsWith(GainsAllCreatureTypes, StringComparison.Ordinal);
        var groupGainsTypes = tail == GainAllCreatureTypes;
        if (gainsTypes) tail = " and gains " + tail[GainsAllCreatureTypes.Length..];
        if (groupGainsTypes) tail = "";
        var lossAfterSize = tail.StartsWith(TrailingLoss, StringComparison.Ordinal);
        if (lossAfterSize) tail = tail[TrailingLoss.Length..];
        var addsTypes = tail == AddsTypes;
        if (addsTypes) tail = "";
        var repeat = tail.StartsWith(EndsThisTurn + " and gains ", StringComparison.Ordinal);
        var bareGrant = match.Groups["form"].Success && tail.StartsWith(And, StringComparison.Ordinal)
            && !tail.StartsWith(" and gains ", StringComparison.Ordinal);
        var grants = repeat ? tail[(EndsThisTurn.Length + " and gains ".Length)..]
            : bareGrant ? tail[And.Length..]
            : tail.StartsWith(" and gains ", StringComparison.Ordinal) ? tail[" and gains ".Length..] : null;
        if (tail.Length > 0 && grants is null || repeat && (!durationLast || durationFirst)) return null;
        if (leadingGrant is not null && grants is not null) return null;
        var abilityWords = grants ?? leadingGrant;
        var keywords = abilityWords is null ? default(Seq<string>) : ReadKeywords(abilityWords, phrase, session);
        if (abilityWords is not null && keywords.Count == 0) return null;
        var p = ReadNumber(match.Groups["p"].ValueSpan);
        var t = ReadNumber(match.Groups["t"].ValueSpan);
        if (p is null && t is null) return null;
        var subject = match.Groups["subject"].Value;
        var excludesSource = subject.EndsWith(Exclusion, StringComparison.Ordinal);
        var noun = excludesSource ? "another " + SliceInfo.Lower(subject[..^Exclusion.Length]) : subject;
        var who = ReadSubject(phrase, session, noun);
        if (who is not (Affected.ThisObject or Affected.Target or Affected.Each or Affected.ControlledByTarget or Affected.TriggeringPermanent))
            return null;
        var shape = match.Groups["form"].Value;
        var choose = match.Groups["choice"].Success;
        if (gainsTypes && (who is not Affected.Target || keywords.Count != 1)
            || groupGainsTypes && (who is not Affected.Each || subject != YourCreatures)
            || (gainsTypes || groupGainsTypes) && (!durationFirst || nextTurn || shape.Length > 0 || loss
                || p is null || p != t)) return null;
        if (choose && (who is not Affected.Target || !durationFirst || nextTurn || shape.Length != 0
            || p is not QuantityDef.Fixed || loss || lossAfterSize || keywords.Count != 0)) return null;
        if (shape.Length > 0 && (p is null || t is null)) return null;
        if (shape.Length == 0 && match.Groups["have"].Value != Have(who))
            return null;
        var hasDuration = durationFirst || durationLast;
        if (!hasDuration && shape.Length == 0 && addedShape is null) return null;
        var form = new EffectDef.BecomeForm(who.SelfWords)
        {
            Subject = who is Affected.ThisObject ? null : who,
            Power = p,
            Toughness = t,
            Duration = (DurationDef?)bound ?? (nextTurn ? DurationDef.UntilYourNextTurn : hasDuration ? DurationDef.UntilEndOfTurn : null),
            DurationFirst = durationFirst,
            LosesAbilities = loss || lossAfterSize,
            LossAfterSize = lossAfterSize,
            AddsTypes = addsTypes || addedShape is not null,
            GainsAllCreatureTypes = gainsTypes || groupGainsTypes,
            Keywords = keywords,
            KeywordsWithoutGains = bareGrant,
            RepeatsDuration = repeat,
            CannotBeBlocked = cannotBeBlocked,
            ChooseSizeValue = choose,
            KeywordsFirst = leadingGrant is not null,
            ExcludesSourceAfterTarget = excludesSource,
            SaysBaseSize = true,
        };
        if (loss && lossAfterSize || addsTypes && shape.Length == 0) return null;
        if (addedShape is not null)
            return who is Affected.ControlledByTarget && p is QuantityDef.Fixed && t is QuantityDef.Fixed
                && ReadType(addedShape, form) is { Type: null, ArtifactCreature: false, Colors.Count: 0 } added
                ? RoundTrip(added, phrase, session) : null;
        if (shape.Length > 0)
        {
            if (ReadType(shape, form) is not { } read || who is Affected.ThisObject && read.ArtifactCreature) return null;
            form = read;
        }
        return RoundTrip(form, phrase, session);
    }

    private static EffectDef.BecomeForm? RoundTrip(EffectDef.BecomeForm form, Phrase phrase, Grammar.Session session)
    {
        var words = ModernWords(form, session);
        return words == phrase.Text || words is not null && SliceInfo.Sentence(words) == phrase.Text ? form : null;
    }

    private static Affected? ReadSubject(Phrase phrase, Grammar.Session session, string noun)
    {
        var words = SliceInfo.Lower(noun);
        if (words == TargetSpec.CreatureDefendingPlayerControls.Description)
            return new Affected.Target(session.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls));
        if (words.EndsWith(" target player controls", StringComparison.Ordinal)
            || words.EndsWith(" target opponent controls", StringComparison.Ordinal))
        {
            var group = words.StartsWith("each ", StringComparison.Ordinal) ? words : "all " + words;
            return TapEffectFamily.ReadGroup(phrase with { Text = "tap " + group }, session)?.Who;
        }
        return EffectPhrases.Subject(session, phrase, noun)
            ?? (words is YourCreatures or OpponentsCreatures
                ? AffectedGroupFamily.ReadSweepGroup("all " + words, phrase.Card) : null);
    }

    private static string? SubjectWords(Affected who, IRenderer renderer)
    {
        if (who is Affected.Target target && renderer.Target(target.Slot) == TargetSpec.CreatureDefendingPlayerControls)
            return TargetSpec.CreatureDefendingPlayerControls.Description;
        if (who is Affected.ControlledByTarget controlled)
        {
            if (TapEffectFamily.GroupWords(controlled, renderer.Target) is not { } words) return null;
            return words.StartsWith("tap all ", StringComparison.Ordinal) ? words[8..] : words[4..];
        }
        if (who is Affected.Each each && AffectedGroupFamily.PrintSweepGroup(each) is { } group
            && group is "all " + YourCreatures or "all " + OpponentsCreatures)
            return group[4..];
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

    internal static string? ModernWords(EffectDef.BecomeForm form, IRenderer renderer, string? earlier = null)
    {
        if (form.SizeSyntax != EffectDef.BecomeForm.SizeWording.Has) return SizeChangeWords(form, renderer);
        var p = PrintNumber(form.Power);
        var t = PrintNumber(form.Toughness);
        if (form.Power is not null && p is null || form.Toughness is not null && t is null) return null;
        var size = (p, t) switch
        {
            (not null, not null) when form.ChooseSizeValue => $"{PowerWords}{p} or {ToughnessWords}{t}",
            (not null, not null) => $"{SizeWords}{p}/{t}",
            (not null, null) => PowerWords + p,
            (null, not null) => ToughnessWords + t,
            _ => null,
        };
        if (size is null) return null;
        var who = form.Who;
        if ((earlier ?? SubjectWords(who, renderer)) is not { } subject) return null;
        if (form.ExcludesSourceAfterTarget && subject.StartsWith("another ", StringComparison.Ordinal))
            subject = subject["another ".Length..] + Exclusion;
        var prefix = !form.DurationFirst ? "" : form.Duration == DurationDef.UntilYourNextTurn
            ? UntilNextTurn + ", " : LeadingDuration;
        var suffix = form.Duration is DurationDef.Conditional bound ? " " + renderer.Render(NodeKind.Duration, bound)
            : form.EndsThisTurn && !form.DurationFirst ? EndsThisTurn : "";
        var loss = form.LosesAbilities && !form.LossAfterSize ? Loss + " and " : "";
        var change = Have(who);
        if (form is { AddsTypes: true, LosesAbilities: true, Subject: Affected.ControlledByTarget,
            Subtypes: [var subtype], Type: null, ArtifactCreature: false })
        {
            var noun = SubtypeNames.Printed(subtype);
            return $"{prefix}{subject}{LoseAndBecome}{SliceInfo.Article(noun)} {noun}{AddsTypes}, and {change} {size}{suffix}";
        }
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
            ? (form.KeywordsWithoutGains ? And : " and gains ")
                + EffectPhrases.KeywordList(renderer, Seq.Of(form.Keywords.Select(keyword => new AbilityDef.Keyword(keyword)).ToArray()))
            : "";
        if (form.GainsAllCreatureTypes)
        {
            if (who is Affected.Each && keywords.Length == 0) keywords = GainAllCreatureTypes;
            else if (who is Affected.Target && keywords.StartsWith(" and gains ", StringComparison.Ordinal))
                keywords = GainsAllCreatureTypes + keywords[" and gains ".Length..];
            else return null;
        }
        var after = form.LossAfterSize ? TrailingLoss : form.AddsTypes ? AddsTypes : "";
        if (form.KeywordsFirst) return $"{prefix}{subject}{keywords[4..]} and {change} {size}{suffix}";
        return $"{prefix}{subject} {loss}{change} {size}{(form.RepeatsDuration ? EndsThisTurn : "")}{after}{keywords}{suffix}"
            + (form.CannotBeBlocked ? Unblockable : "");
    }
}
