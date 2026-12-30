using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's fixed mana activation that makes it an artifact creature until cleanup.</summary>
public sealed class ArtifactAnimationFamily() : FixedAnimationFamily(FamilyName, CardType.Artifact, "Majik-Gaming/majik#6240")
{
    public const string FamilyName = "artifact-animation";

    internal static bool Candidate(string text) => IsCandidate(text, CardType.Artifact);

    internal static ActivatedAbilityDef? ReadFrame(CardEntity? card, string line) =>
        ReadFrame(card, line, CardType.Artifact);
}

/// <summary>The whole-line frame, citation and writer shared by fixed artifact and land animations.</summary>
public abstract class FixedAnimationFamily : WholeLineFamily, IAbilitySourceWriter
{
    private readonly CardType _sourceType;

    private protected FixedAnimationFamily(string name, CardType sourceType, string item) : base(name,
        "CR 205.1b", "CR 400.7", "CR 602.2", "CR 611.2c", "CR 613.1d", "CR 613.1e", "CR 613.1f", "CR 613.4b", "CR 514.2")
    {
        _sourceType = sourceType;
        Info = Info with
        {
            Item = item,
            Form = ProofForm.Scenarios,
            Exclusions = [new(Scenario.Replacement, "CR 611.1, 614.1: changing characteristics creates no event to replace.")],
        };
    }

    internal static bool IsCandidate(string text, CardType sourceType) => text.StartsWith('{')
        && (sourceType == CardType.Land
            ? text.Contains(": " + AnimateArtifactEffectFamily.LandSubject, StringComparison.Ordinal)
                || text.Contains(": " + AnimateArtifactEffectFamily.LandSubjectLast, StringComparison.Ordinal)
            : text.Contains(": " + AnimateArtifactEffectFamily.Subject, StringComparison.Ordinal));

    // The binder has already isolated an unconditional paragraph of the face.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity? card, string line, CardType sourceType)
    {
        if (!IsCandidate(line, sourceType)
            || !line.EndsWith(sourceType == CardType.Land ? AnimateArtifactEffectFamily.LandRetention + "." : " until end of turn.", StringComparison.Ordinal)
            || (card is not null && !LineText.IsA(card, sourceType == CardType.Land ? "Land" : "Artifact")))
            return null;

        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, card, out var grammar);
        return frame is not null && Plain(frame, sourceType) && grammar.Render(NodeKind.Ability, frame) == line ? frame : null;
    }

    protected override LineReading? ReadPrintedLine(PrintedLine paragraph, CardEntity card, string text)
    {
        return paragraph.Face is null && IsCandidate(text, _sourceType) && ReadFrame(card, paragraph.Text, _sourceType) is not null
            ? new LineReading(Name, paragraph.Text[..^1]) : null;
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading) is { } frame ? Render(frame) : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace('+', ','), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private ActivatedAbilityDef? FrameOf(LineReading reading) =>
        reading is { Self: null, Rest: null } && reading.Family == Name ? ReadFrame(null, reading.Parameters + ".", _sourceType) : null;

    private static bool Plain(ActivatedAbilityDef frame, CardType sourceType) => frame is
        {
            Effect: EffectDef.AnimateSelf animation, Costs: [CostDef.Mana mana], Targets.Count: 0,
            FlavorWord: null, ActivatedFrom: null, Boast: false, MaxSpeed: false,
        }
        && frame.Timing == TimingDef.AnyTime && ManaCostFamily.IsFixedCost(mana.Cost)
        && animation.ReplaceCreatureSubtypes == (animation.AddedTypes.Count != 0 && animation.Subtypes.Count != 0)
        && (sourceType == CardType.Land
            ? animation.RetainedType == CardType.Land && animation.AddedTypes is [] or [CardType.Artifact]
            : animation is { RetainedType: null, AddedTypes: [CardType.Artifact], DurationLast: false, AllCreatureTypes: false });

    internal static string Render(ActivatedAbilityDef plain) => Grammar.Engine.Start().Render(NodeKind.Ability, plain);

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Plain(frame, _sourceType) && ReadFrame(null, Render(frame), _sourceType) == frame ? Render(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Plain(frame, _sourceType) && ReadFrame(null, Render(frame), _sourceType) == frame
            ? Write(frame, null) : null;

    internal static AbilitySourceCall Write(ActivatedAbilityDef plain, string? rider, string? grants = null)
    {
        var mana = (CostDef.Mana)plain.Costs[0];
        var animation = (EffectDef.AnimateSelf)plain.Effect;
        var effect = $"new EffectDef.AnimateSelf({DefinitionLiterals.Number(animation.Power)}, "
            + $"{DefinitionLiterals.Number(animation.Toughness)}, {WriteList(animation.Subtypes, type => $"CardSubtype.{type}")}, "
            + $"{WriteList(animation.Colors, color => $"ManaColor.{color}")}, {WriteList(animation.Keywords, DefinitionLiterals.Literal)}, "
            + $"{WriteList(animation.AddedTypes, type => $"CardType.{type}")}, "
            + $"ReplaceCreatureSubtypes: {(animation.ReplaceCreatureSubtypes ? "true" : "false")}"
            + (animation.RetainedType is { } retained ? $", RetainedType: CardType.{retained}" : "")
            + (animation.DurationLast ? ", DurationLast: true" : "")
            + (animation.AllCreatureTypes ? ", AllCreatureTypes: true" : "") + ")"
            + (grants is null ? "" : $" {{ Grants = {grants} }}");
        if (rider is not null) effect = $"new EffectDef.Sequence(Seq.Of<EffectDef>({effect}, {rider}))";
        var call = $"Activated(static c => c.Mana({DefinitionLiterals.Literal(mana.Cost)}), static _ => {{ }}, {effect})";
        return AbilitySourceCall.Needing(call, rider is null
            ? ["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]
            : ["Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.ValueObjects"]);
    }

    private static string WriteList<T>(Seq<T> list, Func<T, string> source) =>
        list.Count == 0 ? "default" : $"Seq.Of({string.Join(", ", list.Select(source))})";
}
