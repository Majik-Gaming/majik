using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.CardText.Families;

/// <summary>Sacrifice a Treasure to play the top card of your library this turn (CR 602.2b, 701.21a, 611.2a).</summary>
public sealed class TreasureExileActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "treasure-exile-activation";

    public TreasureExileActivationFamily() : base(FamilyName, "CR 113.7a", "CR 205.3g", "CR 305.2", "CR 400.7",
        "CR 514.2", "CR 602.2b", "CR 611.2a", "CR 701.21a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350720496",
        Form = ProofForm.Scenarios,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Sacrifice a Treasure: ", "Exile the top card of your library."];

    private protected override bool Candidate(string line) =>
        line.StartsWith("Sacrifice a Treasure: ", StringComparison.Ordinal);

    private protected override bool AcceptsCost(CostDef cost) => ActivationCostRows.Treasure.Accepts(cost);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef.ExileTopForPlay>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool Accepts(ActivatedAbilityDef frame) => Matches(frame);

    internal static bool Matches(ActivatedAbilityDef frame) => frame is
    {
        Costs: [var cost], Targets.Count: 0, FlavorWord: null,
        Effect: EffectDef.ExileTopForPlay
        {
            Count: QuantityDef.Fixed { Value: 1 }, Expiry: ExilePlayExpiry.EndOfTurn,
            StillExiled: null, Words.DurationElsewhere: false,
        },
    } && frame.Timing == TimingDef.AnyTime && ActivationCostRows.Treasure.Accepts(cost);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";
}
