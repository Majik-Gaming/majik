using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A targeted activation reads a counted top-library exile, one free instant or sorcery cast,
/// and the opponent's random library bottom (CR 115.1c, 401.4, 608.2g–h).</summary>
public sealed class ActivatedOpponentExileCastFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-opponent-exile-cast";
    private const string Target = "target opponent";
    private const string Head = "Target opponent exiles the top X cards of their library, where X is ";
    private const string Tail = ". You may cast an instant or sorcery spell from among them without paying its mana cost."
        + " Then that player puts the rest on the bottom of their library in a random order";
    private const string Lands = "the number of differently named lands you control";

    public ActivatedOpponentExileCastFamily() : base(FamilyName, "CR 115.1c", "CR 118.9", "CR 400.7",
        "CR 401.4", "CR 608.2g", "CR 608.2h", "CR 701.13") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984461",
        Form = ProofForm.PerCardGames,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Tail];

    private protected override string ProvedAbilityWord => "Strange new worlds";

    private protected override bool Candidate(string line) =>
        line.Contains(Head, StringComparison.Ordinal) && line.Contains(Tail, StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Head + Lands + Tail
        && grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = Target }) is { } target
        && grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = Lands }) is { } count
            ? new EffectDef.ExileOpponentLibraryAndCastSpell(grammar.DeclareTarget(target), count) : null;

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.ExileOpponentLibraryAndCastSpell;

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Targets: [var target], Timing: var timing, Costs: [CostDef.Mana, CostDef.TapSelf],
            Effect: EffectDef.ExileOpponentLibraryAndCastSpell { TargetSlot: 0, Count: var count } }
        && timing == TimingDef.AnyTime && target == TargetSpec.Opponent() && CountQuantityFamily.CountedWords(count) == Lands;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileOpponentLibraryAndCastSpell { Count: var count }
            ? Head + renderer.Render(NodeKind.Quantity, count) + Tail : null;
}
