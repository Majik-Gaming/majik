using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Activated abilities that prevent the chosen source's next damage to their controller (CR 602.2b, 615.8).</summary>
public sealed class ChosenSourceShieldActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "chosen-source-shield-activation";

    public ChosenSourceShieldActivationFamily() : base(FamilyName, "CR 602.2b", "CR 609.7a", "CR 615.5", "CR 615.8") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362029283",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["source of your choice", ": "];

    private protected override bool Candidate(string line) =>
        line.IndexOf(": ", StringComparison.Ordinal) is >= 0 and var colon
        && ChosenSourceShieldWords.Candidate(line.AsSpan(colon + 2));

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) => ChosenSourceShieldWords.Read(phrase);

    private protected override bool AcceptsCost(CostDef cost) => base.AcceptsCost(cost)
        || ActivationCostRows.Accepts(ActivationCostRows.Further, cost) || ActivationCostRows.Life.Accepts(cost);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => frame.Effect is EffectDef.PreventNextFromChosenSource;

    private protected override bool Accepts(ActivatedAbilityDef frame) => frame is { Targets.Count: 0 }
        && frame.Effect is EffectDef.PreventNextFromChosenSource
        && frame.Costs is [CostDef.Mana] or [CostDef.Mana, CostDef.TapSelf]
            or [CostDef.Mana, CostDef.TapSelf, CostDef.Discard] or [CostDef.Mana, CostDef.Life];

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PreventNextFromChosenSource shield ? ChosenSourceShieldWords.Render(shield) : null;
}
