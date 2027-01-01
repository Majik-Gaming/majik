using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Becomes [a color]" is one layer 5 instruction in spells, activations and triggers (CR 105.3, 613.1e).</summary>
internal sealed class ChangeColorsRow : TriggerInstructionRow
{
    internal const string EndOfTurn = "until end of turn";
    private const string Color = "the color of your choice";
    private const string Colors = "the color or colors of your choice";
    private const string Addition = " in addition to its other colors";

    internal override string Id => "change-colors";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ChangeColors),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [],
        OtherRecords: [typeof(EffectDef.Sequence)])
    {
        CountedCandidate = static words => words.Contains(" become", StringComparison.Ordinal),
    };

    internal override bool Records(EffectDef effect) => ColorStep(effect) is not null;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => false;
    internal override bool MatchesExposed(EffectDef effect) => Records(effect);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        ColorStep(effect)?.Who is Affected.Target
            ? targets is [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield } or SpellSelector or SpellOrPermanentSelector, CountIsX: false, MaximumQuantity: null, EachOpponent: false }]
            : targets.Count == 0;

    internal override int? TargetSlot(EffectDef effect) =>
        ColorStep(effect)?.Who is Affected.Target target ? target.Slot : null;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = ColorStep(effect)?.Who;
        if (who is Affected.AttachedHost) return TriggerOffer.Host;
        return who?.AsAntecedent switch
        {
            Referent.Source => Named(who?.SelfWords, TriggerOffer.SourcePermanent),
            Referent.TriggeringPermanent => TriggerOffer.BattlefieldCreature,
            _ => TriggerOffer.None,
        };
    }

    internal override bool MayBeOptional(EffectDef effect) => Records(effect);

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) => Read(phrase, session);

    internal static EffectDef? Read(Phrase phrase, IGrammar session)
    {
        if (PumpAndGrantEffectFamily.ReadColorSequence(phrase, session) is { } sequence) return sequence;
        var words = phrase.Text;
        var first = words.StartsWith("Until end of turn, ", StringComparison.OrdinalIgnoreCase);
        if (first) words = words["Until end of turn, ".Length..];
        var last = words.EndsWith(" " + EndOfTurn, StringComparison.Ordinal);
        if (last) words = words[..^(" " + EndOfTurn).Length];
        if (first && last) return null;
        var verb = words.IndexOf(" become", StringComparison.Ordinal);
        if (verb <= 0) return null;
        var ending = words.IndexOf(' ', verb + 1);
        if (ending < 0) return null;
        var duration = first || last ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite;
        if (ReadChange(words[(ending + 1)..], new Affected.ThisObject(), duration) is not { } change) return null;
        var subject = words[..verb];
        var who = ReadSubject(phrase, session, subject);
        return who is not null && EffectPhrases.Agrees(who, words[(verb + 1)..ending], "become")
            ? change with { Who = who, DurationFirst = first } : null;
    }

    internal static Affected? ReadSubject(Phrase phrase, IGrammar grammar, string subject)
    {
        var lowered = SliceInfo.Lower(subject);
        if (lowered == "that creature" && phrase.Referent == Referent.TriggeringPermanent)
            return new Affected.TriggeringPermanent(lowered);
        if (subject.Contains("spell", StringComparison.Ordinal)
            && (SpellOrPermanentTargetPhrase.Read(lowered) ?? StackTargetPhrase.ReadSpell(lowered)) is { } stack)
            return new Affected.Target(grammar.DeclareTarget(stack));
        return EffectPhrases.Subject(grammar, phrase, subject);
    }

    internal static EffectDef.ChangeColors? ReadChange(string words, Affected who, DurationDef duration)
    {
        var add = words.EndsWith(Addition, StringComparison.Ordinal);
        if (add) words = words[..^Addition.Length];
        return words switch
        {
            Color => new(who, default, ColorChangeChoice.One, duration, add),
            Colors => new(who, default, ColorChangeChoice.OneOrMore, duration, add),
            "colorless" when !add => new(who, default, ColorChangeChoice.Fixed, duration),
            "white" or "blue" or "black" or "red" or "green" =>
                new(who, Seq.Of(Enum.Parse<ManaColor>(words, ignoreCase: true)), ColorChangeChoice.Fixed, duration, add),
            _ => null,
        };
    }

    internal static string Predicate(EffectDef.ChangeColors change) =>
        EffectPhrases.Verb(change.Who, "become") + " " + (change.Choice switch
        {
            ColorChangeChoice.One => Color,
            ColorChangeChoice.OneOrMore => Colors,
            _ => change.Colors.Count == 0 ? "colorless" : change.Colors.Single().ToString().ToLowerInvariant(),
        }) + (change.InAddition ? Addition : "");

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.Sequence sequence && ColorStep(sequence) is not null)
            return PumpAndGrantEffectFamily.RenderColorSequence(sequence, renderer);
        if (effect is not EffectDef.ChangeColors change) return null;
        var subject = change.Who is Affected.Target target
            && renderer.Target(target.Slot).Filter is SpellSelector or SpellOrPermanentSelector
                ? renderer.Target(target.Slot).Description : change.Who.InstructionWords(renderer);
        var sentence = subject + " " + Predicate(change);
        return change.Duration == DurationDef.Indefinite ? sentence
            : change.DurationFirst ? "Until end of turn, " + SliceInfo.Lower(sentence)
            : sentence + " " + EndOfTurn;
    }

    private static EffectDef.ChangeColors? ColorStep(EffectDef effect) => effect as EffectDef.ChangeColors
        ?? (effect is EffectDef.Sequence sequence ? PumpAndGrantEffectFamily.ColorStep(sequence) : null);
}
