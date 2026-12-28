using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>An activated line that exiles a card chosen by each indicated player, with a separate optional choice
/// for its controller (CR 101.4, 602.2, 608.2c–d).</summary>
public sealed class ActivatedEachPlayerExilesFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-each-player-exiles";
    private const string Opponent = "Each opponent exiles a card from their graveyard";
    private const string Each = "Each player exiles a card from their graveyard";
    private const string Own = "You may exile a card from your graveyard";
    private const string Separator = ". ";

    public ActivatedEachPlayerExilesFamily() : base(FamilyName, "CR 101.4", "CR 602.2b", "CR 607.2a", "CR 608.2c", "CR 701.13a")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350973142",
            Form = ProofForm.Scenarios,
            Wordings = ["each opponent", "each player"],
        };

    // The printed cohort is incomplete until its linked return line can be played.
    public override bool ClaimsNoCardYet => true;

    protected override IReadOnlyList<string> RequiredWords { get; } = [" exiles a card from their graveyard. "];

    private protected override bool Candidate(string line) => line.StartsWith("{T}: Each ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text.AsSpan();
        var split = words.IndexOf(Separator, StringComparison.Ordinal);
        if (split < 0 || !words[(split + Separator.Length)..].SequenceEqual(Own)) return null;
        var who = words[..split] switch
        {
            Opponent => ZoneCardChoosers.EachOpponent,
            Each => ZoneCardChoosers.EachPlayer,
            _ => (ZoneCardChoosers?)null,
        };
        return who is { } chosen ? new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.EachPlayerExiles(chosen, ZoneType.Graveyard),
            new EffectDef.EachPlayerExiles(ZoneCardChoosers.You, ZoneType.Graveyard, Optional: true))) : null;
    }

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Costs: [CostDef.TapSelf], Targets.Count: 0, FlavorWord: null }
        && frame.Timing == TimingDef.AnyTime && Subject(frame.Effect) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => Subject(frame.Effect) switch
    {
        ZoneCardChoosers.EachOpponent => "opponents",
        _ => "players",
    };

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) => Subject(effect) switch
    {
        ZoneCardChoosers.EachOpponent => Opponent + Separator + Own,
        ZoneCardChoosers.EachPlayer => Each + Separator + Own,
        _ => null,
    };

    private static ZoneCardChoosers? Subject(EffectDef effect) => effect is EffectDef.Sequence
    {
        Steps:
        [
            EffectDef.EachPlayerExiles
            {
                Who: ZoneCardChoosers.EachPlayer or ZoneCardChoosers.EachOpponent,
                From: ZoneType.Graveyard, Optional: false,
            } first,
            EffectDef.EachPlayerExiles { Who: ZoneCardChoosers.You, From: ZoneType.Graveyard, Optional: true } second,
        ],
    } && effect.GetType() == typeof(EffectDef.Sequence) && first.ForLinked == second.ForLinked ? first.Who : null;
}
