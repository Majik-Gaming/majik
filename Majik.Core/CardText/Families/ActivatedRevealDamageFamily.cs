using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The tap activation that reveals, draws, and deals damage to a random opponent.</summary>
public sealed class ActivatedRevealDamageFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-reveal-damage";

    public ActivatedRevealDamageFamily() : base(FamilyName, "CR 101.4", "CR 113.7a", "CR 115.10a", "CR 120.4",
        "CR 120.8", "CR 121.2c", "CR 602.2b", "CR 608.2h", "CR 701.20", "CR 800.4a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985460",
        Form = ProofForm.Scenarios,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [RevealTopRandomDamageInstruction.Damage];

    private protected override bool Candidate(string line) =>
        line.StartsWith("{T}: ", StringComparison.Ordinal)
        && line.Contains(RevealTopRandomDamageInstruction.Damage, StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        RevealTopRandomDamageInstruction.Read(phrase);

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        RevealTopDamageActivation.Matches(frame)
        && RevealTopDamageActivation.DamageOf(frame.Effect)?.PrintedSource is { Length: > 0 };

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        RevealTopRandomDamageInstruction.Print(effect);
}
