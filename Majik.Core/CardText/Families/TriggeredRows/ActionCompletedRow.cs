using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.2. One completion event supplies the actor and, for explore or connive, the exact creature.</summary>
internal sealed class ActionCompletedRow : WatchedTriggerEventRow<TriggerDef.ActionCompleted>
{
    internal override string Id => "action-completed";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.NewToken | TriggerOffer.Once
        | (((TriggerDef.ActionCompleted)trigger).NamesCreature ? TriggerOffer.Object : TriggerOffer.None);

    internal override IEnumerable<TriggerDef> Examples =>
        Enum.GetValues<WatchedAction>().Select(action => new TriggerDef.ActionCompleted(action));

    protected override string SourceIn(TriggerDef.ActionCompleted trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.ActionCompleted(WatchedAction.{trigger.Action})";

    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        effect.CausesWatchedAction((TriggerDef.ActionCompleted)trigger);
}

public sealed class ActionCompletedTriggerFamily : INodeFamily<TriggerDef.ActionCompleted>
{
    private const string Whenever = "Whenever ";

    public string Id => "trigger.action-completed";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ActionCompleted);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2", "CR 701.22d", "CR 701.25d", "CR 701.44c", "CR 701.50f");

    public TriggerDef.ActionCompleted? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        Whenever + "you surveil" => new(WatchedAction.Surveil),
        Whenever + "you scry or surveil" => new(WatchedAction.ScryOrSurveil),
        Whenever + "a creature you control explores" => new(WatchedAction.Explore),
        Whenever + "a creature you control connives" => new(WatchedAction.Connive),
        _ => null,
    };

    public string Render(TriggerDef.ActionCompleted node, IRenderer renderer) => Whenever + WordsOf(node.Action);

    internal static string WordsOf(WatchedAction action) => action switch
    {
        WatchedAction.Surveil => "you surveil",
        WatchedAction.ScryOrSurveil => "you scry or surveil",
        WatchedAction.Explore => "a creature you control explores",
        WatchedAction.Connive => "a creature you control connives",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };
}
