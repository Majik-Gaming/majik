using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"[costs]: Draw a card." and "[costs]: You gain 1 life.": an activation whose whole effect is one instruction of
/// <see cref="SimpleInstructionRows"/>, done by the ability's controller as it resolves (CR 602.2b, 608.2c, 109.5). The
/// costs are paid as it is activated, so a source sacrificed for them does not stop it (CR 113.7a).</summary>
/// <remarks>The frame, the costs, what is refused and the citation are <see cref="ActivatedLineFamily"/>'s. The partition is
/// the instruction row. A target, "may", "each player", a counted number and a second instruction have no row. A frame
/// an earlier draw family prints stays that family's.</remarks>
public sealed class SimpleActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "simple-activation";

    // The other families of an activated draw; SacrificedPowerDraw counts its cards and is no fixed number.
    private static readonly IAbilitySourceWriter[] Draws =
        [new ArtifactSacrificeDrawFamily(), new SacrificeSourceFixedDrawFamily(), new SourceCounterDrawFamily(),
            new CommanderIdentityLifeDrawFamily()];

    public SimpleActivationFamily() : base(FamilyName, "CR 602.2", "CR 602.2b", "CR 601.2h", "CR 602.5b", "CR 602.5d",
        "CR 608.2c", "CR 109.5", "CR 113.7a", "CR 302.6", "CR 701.21a", "CR 119.3", "CR 121.1") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.Scenarios,
        Partitions = [SimpleInstructionRows.Draw, SimpleInstructionRows.GainLife],
    };

    private protected override bool Candidate(string line) => SimpleInstructionRows.MayHold(line);

    // The frame hands over the sentence with its capital; the effect readers read it as inside a sentence.
    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame.Targets.Count == 0 && SimpleInstructionRows.Of(frame.Effect) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) =>
        SimpleInstructionRows.Of(frame.Effect)!.Partition;

    private protected override IReadOnlyList<IAbilitySourceWriter> Earlier => Draws;
}
