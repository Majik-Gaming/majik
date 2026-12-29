using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 121.2, 602.2, 608.2h. An activation draws for the permanents that entered this turn and still match
/// the printed description. It fixes the count before the first draw.</summary>
public sealed class RecentEntrantDrawActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "recent-entrant-draw-activation";

    public RecentEntrantDrawActivationFamily() : base(FamilyName, "CR 121.2", "CR 400.7", "CR 602.2", "CR 608.2h")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Draw ", " for each "];

    private protected override bool Candidate(string line) =>
        line.Contains(": Draw ", StringComparison.Ordinal) && line.Contains(" for each ", StringComparison.Ordinal)
        && EntryHistoryPhrase.EndsSentence(line);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef.Draw>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.Draw
        {
            Count: QuantityDef.Scaled { Inner: QuantityDef.InView
            {
                Expression: Quantity.CountOf { Selector: ZoneSelector { Filter: var filter } },
            } },
        } && (StaticBonusFamily.GroupTerms.Has(filter, EntryHistoryPhrase.Short)
            || StaticBonusFamily.GroupTerms.Has(filter, EntryHistoryPhrase.Long));

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame.Targets.Count == 0 && frame.Timing == TimingDef.AnyTime && CouldWriteFrame(frame);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";
}
