using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An activation whose effect taps a group chosen as it resolves (CR 602.2, 608.2h, 701.26a).</summary>
public sealed class ActivatedTapGroupFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-tap-group";
    public ActivatedTapGroupFamily() : base(FamilyName, "CR 602.2", "CR 608.2b", "CR 608.2h", "CR 701.26a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
            Form = ProofForm.Scenarios,
            Partitions = ["group"],
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Tap "];
    private protected override bool Candidate(string line) =>
        line.Contains(": Tap all ", StringComparison.Ordinal) || line.Contains(": Tap each ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        TapEffectFamily.ReadGroup(phrase, grammar);

    private protected override bool AcceptsEffect(EffectDef effect) =>
        effect is EffectDef.Tap { Who: Affected.Each or Affected.ControlledByTarget };

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        TapEffectFamily.StandaloneGroupWords(frame.Effect, frame.Targets) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "group";
}
