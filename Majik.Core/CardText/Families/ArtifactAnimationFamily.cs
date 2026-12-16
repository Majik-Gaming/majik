using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's fixed mana activation that makes it an artifact creature until cleanup.</summary>
public sealed class ArtifactAnimationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "artifact-animation";
    private const string Duration = " until end of turn.";

    public ArtifactAnimationFamily() : base(FamilyName,
        "CR 205.1b", "CR 400.7", "CR 602.2", "CR 611.2c", "CR 613.1d", "CR 613.1e", "CR 613.1f", "CR 613.4b", "CR 514.2") =>
        Info = Info with
        {
            Item = "Majik-Gaming/majik#6240",
            Form = ProofForm.Scenarios,
            Exclusions = [new(Scenario.Replacement, "CR 611.1, 614.1: changing characteristics creates no event to replace.")],
        };

    internal static bool Candidate(string text) => text.StartsWith('{')
        && text.Contains(": " + AnimateArtifactEffectFamily.Subject, StringComparison.Ordinal);

    // The binder has already isolated an unconditional paragraph of the face.
    internal static ActivatedAbilityDef? ReadFrame(CardEntity? card, string line)
    {
        if (!Candidate(line) || !line.EndsWith(Duration, StringComparison.Ordinal)
            || (card is not null && !LineText.IsA(card, "Artifact")))
            return null;

        var grammar = Grammar.Engine.Start(card);
        var frame = grammar.Read<ActivatedAbilityDef>(NodeKind.Ability, new Phrase(line, card));
        return frame is not null && Plain(frame) && grammar.Render(NodeKind.Ability, frame) == line ? frame : null;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        var line = LineText.Bare(text);
        return LineText.UnconditionalParagraph(card, line) is { Face: null } paragraph && ReadFrame(card, paragraph.Text) is not null
            ? new LineReading(Name, paragraph.Text[..^1]) : null;
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading) is { } frame ? Render(frame) : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    public override LineReading? Uncite(string citation, CardEntity? card = null) =>
        base.Uncite(citation.Replace('+', ','), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static ActivatedAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? ReadFrame(null, reading.Parameters + ".") : null;

    private static bool Plain(ActivatedAbilityDef frame) => frame is
        {
            Effect: EffectDef.AnimateSelf animation, Costs: [CostDef.Mana mana], Targets.Count: 0,
            FlavorWord: null, ActivatedFrom: null, Boast: false, MaxSpeed: false,
        }
        && frame.Timing == TimingDef.AnyTime && ManaCostFamily.IsFixedCost(mana.Cost)
        && animation.ReplaceCreatureSubtypes == (animation.Subtypes.Count != 0);

    internal static string Render(ActivatedAbilityDef plain) => Grammar.Engine.Start().Render(NodeKind.Ability, plain);

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Plain(frame) && ReadFrame(null, Render(frame)) == frame ? Render(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Plain(frame) && ReadFrame(null, Render(frame)) == frame
            ? Write(frame, null) : null;

    internal static AbilitySourceCall Write(ActivatedAbilityDef plain, string? rider)
    {
        var mana = (CostDef.Mana)plain.Costs[0];
        var animation = (EffectDef.AnimateSelf)plain.Effect;
        var effect = $"new EffectDef.AnimateSelf({DefinitionLiterals.Number(animation.Power)}, "
            + $"{DefinitionLiterals.Number(animation.Toughness)}, {WriteList(animation.Subtypes, type => $"CardSubtype.{type}")}, "
            + $"{WriteList(animation.Colors, color => $"ManaColor.{color}")}, {WriteList(animation.Keywords, DefinitionLiterals.Literal)}, "
            + $"ReplaceCreatureSubtypes: {(animation.ReplaceCreatureSubtypes ? "true" : "false")})";
        if (rider is not null) effect = $"new EffectDef.Sequence(Seq.Of<EffectDef>({effect}, {rider}))";
        var call = $"Activated(static c => c.Mana({DefinitionLiterals.Literal(mana.Cost)}), static _ => {{ }}, {effect})";
        return AbilitySourceCall.Needing(call, rider is null
            ? ["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]
            : ["Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.ValueObjects"]);
    }

    private static string WriteList<T>(Seq<T> list, Func<T, string> source) =>
        list.Count == 0 ? "default" : $"Seq.Of({string.Join(", ", list.Select(source))})";
}
