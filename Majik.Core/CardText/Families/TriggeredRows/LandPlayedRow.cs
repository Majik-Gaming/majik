using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When you play another land" and its kin follow the special action itself (CR 305.1, 305.4).</summary>
internal sealed class LandPlayedRow : WatchedTriggerEventRow<TriggerDef.LandPlayed>
{
    internal override string Id => "land-played";
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.LandPlayed { Who: not TriggerPlayer.You } ? TriggerOffer.Player : TriggerOffer.None);
    internal override IEnumerable<TriggerDef> Examples => LandPlayedTriggerFamily.Printed;
    protected override string SourceIn(TriggerDef.LandPlayed played, DefinitionSourceWriter writer)
    {
        List<string> set = [];
        if (played.Another) set.Add("Another = true");
        if (played.Nonbasic) set.Add("Nonbasic = true");
        if (played.SaysWhen) set.Add("SaysWhen = true");
        return $"new TriggerDef.LandPlayed(TriggerPlayer.{played.Who})"
            + (set.Count == 0 ? "" : " { " + string.Join(", ", set) + " }");
    }
}

public sealed class LandPlayedTriggerFamily : INodeFamily<TriggerDef.LandPlayed>
{
    /// <summary>The heads a printed card says. Another combination of the words has no game, so it is not read.</summary>
    internal static readonly TriggerDef.LandPlayed[] Printed =
    [
        new(TriggerPlayer.You) { Another = true, SaysWhen = true },
        new(TriggerPlayer.You),
        new(TriggerPlayer.AnOpponent),
        new(TriggerPlayer.AnOpponent) { Nonbasic = true, SaysWhen = true },
        new(TriggerPlayer.APlayer),
    ];

    // Built once: every trigger head of the pool is compared with them.
    private static readonly string[] Heads = [.. Printed.Select(HeadOf)];

    public string Id => "trigger.land-played";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.LandPlayed);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 205.4c", "CR 305.1", "CR 305.4", "CR 603.2");
    public TriggerDef.LandPlayed? Read(Phrase phrase, IGrammar grammar) =>
        Array.IndexOf(Heads, phrase.Text) is >= 0 and var at ? Printed[at] : null;
    public string Render(TriggerDef.LandPlayed node, IRenderer renderer) => HeadOf(node);

    internal static string HeadOf(TriggerDef.LandPlayed node) => (node.SaysWhen ? "When " : "Whenever ") + node.Words;
}
