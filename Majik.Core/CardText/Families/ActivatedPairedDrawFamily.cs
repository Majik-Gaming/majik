using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The activated carrier of a paired draw (CR 602.2b, 121.2c), with fixed mana, self-tap or both.</summary>
public sealed class ActivatedPairedDrawFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-paired-draw";

    public ActivatedPairedDrawFamily() : base(FamilyName, "CR 121.2c", "CR 302.6", "CR 602.2b", "CR 608.2b")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348967017",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": " + PairedDrawPhrase.SentenceStart];

    private protected override bool Candidate(string line) =>
        line.Contains(": " + PairedDrawPhrase.SentenceStart, StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        PairedDrawPhrase.Read(phrase, grammar);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.PlayersDraw { Who: Drawers.YouAnd, Count: QuantityDef.Fixed };

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Targets: [var target], FlavorWord: null }
        && frame.Costs is [CostDef.Mana] or [CostDef.TapSelf] or [CostDef.Mana, CostDef.TapSelf]
        && frame.Timing == TimingDef.AnyTime && target == TargetSpec.Opponent()
        && CouldWriteFrame(frame) && PairedDrawPhrase.Render(frame.Effect, slot: 0) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        PairedDrawPhrase.Render(effect, slot: 0);
}
