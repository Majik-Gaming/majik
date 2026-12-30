using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [a player] cycles a card" (CR 702.29c, 603.2). "That player" is the one who cycled.</summary>
internal sealed class PlayerCyclesRow : WatchedTriggerEventRow<TriggerDef.PlayerCycles>
{
    internal override string Id => "player-cycles";

    internal override bool ReservesRecords => true;

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | (((TriggerDef.PlayerCycles)trigger).Who == TriggerPlayer.You ? TriggerOffer.None : TriggerOffer.Player);

    internal override IEnumerable<TriggerDef> Examples => PlayerCyclesTriggerFamily.Events();

    protected override string SourceIn(TriggerDef.PlayerCycles cycles, DefinitionSourceWriter writer) =>
        $"new TriggerDef.PlayerCycles(TriggerPlayer.{cycles.Who}" + (cycles.Another ? ", another: true)" : ")");
}

/// <summary>"Whenever [you cycle|an opponent cycles|a player cycles] [a|another] card" (CR 702.29c).</summary>
public sealed class PlayerCyclesTriggerFamily : INodeFamily<TriggerDef.PlayerCycles>
{
    private const string Whenever = "Whenever ";

    private static readonly (TriggerPlayer Who, string Cycles)[] Subjects =
    [
        (TriggerPlayer.You, "you cycle "),
        (TriggerPlayer.AnOpponent, "an opponent cycles "),
        (TriggerPlayer.APlayer, "a player cycles "),
    ];

    internal static IEnumerable<TriggerDef.PlayerCycles> Events()
    {
        foreach (var (who, _) in Subjects)
        {
            yield return new(who);
            yield return new(who, another: true);
        }
    }

    public string Id => "trigger.player-cycles";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.PlayerCycles);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2", "CR 702.29c", "CR 702.29f");

    public TriggerDef.PlayerCycles? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Whenever, StringComparison.Ordinal) || !text.Contains(" cycle", StringComparison.Ordinal))
            return null;
        foreach (var node in Events())
            if (text == Print(node)) return node;
        return null;
    }

    public string Render(TriggerDef.PlayerCycles node, IRenderer renderer) => Print(node);

    private static string Print(TriggerDef.PlayerCycles node) => Whenever + WordsOf(node);

    internal static string WordsOf(TriggerDef.PlayerCycles node) =>
        Array.Find(Subjects, subject => subject.Who == node.Who).Cycles + (node.Another ? "another card" : "a card");
}
