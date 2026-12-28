using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An activation whose controller draws, then may put a land from their current hand onto the battlefield.</summary>
public sealed class ActivatedDrawThenHandEntryFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-draw-then-hand-entry";

    public ActivatedDrawThenHandEntryFamily() : base(FamilyName, "CR 121.2", "CR 302.6", "CR 305.4",
        "CR 400.2", "CR 602.2b", "CR 608.2c", "CR 608.2d") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984521",
        Form = ProofForm.PerCardGames,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } =
        [": Draw a card", " may put a land card from your hand onto the battlefield"];

    private protected override bool Candidate(string line) =>
        line.Contains(": Draw a card", StringComparison.Ordinal)
        && line.Contains(" land card from your hand onto the battlefield", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        HandEntryRows.ReadDrawThenEntry(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar);

    internal static bool Matches(ActivatedAbilityDef frame) => frame.Targets.Count == 0
        && frame.Timing == TimingDef.AnyTime
        && frame.Costs is [CostDef.Mana] or [CostDef.Mana, CostDef.TapSelf]
        && HandEntryRows.IsDrawThenEntry(frame.Effect)
        && frame.Effect is EffectDef.Instructions
        {
            Steps:
            [
                EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
                EffectDef.MayPutFromHand
                {
                    What: CostSpellFilter.Type { Value: CardType.Land },
                    MaximumCount: null, MaximumManaValue: null,
                },
            ],
        };

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => Matches(frame);

    private protected override bool Accepts(ActivatedAbilityDef frame) => Matches(frame);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        HandEntryRows.RenderDrawThenEntry((EffectDef.Instructions)effect, renderer);
}
