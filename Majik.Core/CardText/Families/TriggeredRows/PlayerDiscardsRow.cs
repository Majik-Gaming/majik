using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A discard batch offers its count and, when pronounced as another player, the discarder (CR 603.2c, 701.9a).</summary>
internal sealed class PlayerDiscardsRow : WatchedTriggerEventRow<TriggerDef.PlayerDiscards>
{
    internal override string Id => "player-discards";

    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.PlayerDiscards(TriggerPlayer.You), new TriggerDef.PlayerDiscards(TriggerPlayer.AnOpponent),
            new TriggerDef.PlayerDiscards(TriggerPlayer.APlayer), new TriggerDef.PlayerDiscards(TriggerPlayer.APlayer, AcrossPlayers: true)];

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.DiscardAmount
        | (trigger.Referent == Referent.TriggeringPlayer ? TriggerOffer.Player : TriggerOffer.None);

    protected override string SourceIn(TriggerDef.PlayerDiscards trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.PlayerDiscards(TriggerPlayer.{trigger.Who}{(trigger.AcrossPlayers ? ", AcrossPlayers: true" : "")})";
}

public sealed class PlayerDiscardsTriggerFamily : INodeFamily<TriggerDef.PlayerDiscards>
{
    private const string Whenever = "Whenever ";
    private const string You = "you discard one or more cards";
    private const string Opponent = "an opponent discards one or more cards";
    internal const string AllDiscard = "one or more players discard one or more cards";
    private const string Anyone = "a player discards one or more cards";

    public string Id => "trigger.player-discards";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.PlayerDiscards);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2c", "CR 701.9a", "CR 109.5");

    public TriggerDef.PlayerDiscards? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        Whenever + You => new(TriggerPlayer.You),
        Whenever + Opponent => new(TriggerPlayer.AnOpponent),
        Whenever + AllDiscard => new(TriggerPlayer.APlayer, AcrossPlayers: true),
        Whenever + Anyone => new(TriggerPlayer.APlayer),
        _ => null,
    };

    public string Render(TriggerDef.PlayerDiscards node, IRenderer renderer) => Whenever + WordsOf(node);

    internal static string WordsOf(TriggerDef.PlayerDiscards trigger) => trigger switch
    {
        { AcrossPlayers: true, Who: TriggerPlayer.APlayer } => AllDiscard,
        { AcrossPlayers: false, Who: TriggerPlayer.You } => You,
        { AcrossPlayers: false, Who: TriggerPlayer.AnOpponent } => Opponent,
        { AcrossPlayers: false, Who: TriggerPlayer.APlayer } => Anyone,
        _ => throw new ArgumentOutOfRangeException(nameof(trigger)),
    };
}
