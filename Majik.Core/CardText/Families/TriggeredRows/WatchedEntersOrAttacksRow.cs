using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class WatchedEntersOrAttacksRow : WatchedTriggerEventRow<TriggerDef.WatchedEntersOrAttacks>
{
    internal const string Name = "watched-entry-or-attack";

    internal override string Id => Name;
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Object | TriggerOffer.WatchedEntryOrAttack;
    internal override TriggerOffer RequiredInstructionOffers(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent } ? TriggerOffer.None : TriggerOffer.WatchedEntryOrAttack;
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.WatchedEntersOrAttacks(TriggerPlayer.You, new ObjectFilter.IsCommander())];

    protected override string? SourceIn(TriggerDef.WatchedEntersOrAttacks trigger, DefinitionSourceWriter writer) =>
        writer.Filter(trigger.What) is { } filter
            ? $"new TriggerDef.WatchedEntersOrAttacks(TriggerPlayer.{trigger.Whose}, {filter})" : null;
}

/// <summary>A watched permanent enters or attacks (CR 603.6a, 508.3a). Commander is a card designation,
/// and "you control" is read at the event regardless of who owns that card (CR 109.5, 903.3, 903.3d).</summary>
public sealed class WatchedEntersOrAttacksTriggerFamily : INodeFamily<TriggerDef.WatchedEntersOrAttacks>
{
    private const string Whenever = "Whenever ";
    private const string ControlledCommander = "a commander you control";
    internal const string Verb = " enters or attacks";

    public string Id => "trigger.watched-entry-or-attack";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.WatchedEntersOrAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.6a", "CR 508.3a", "CR 903.3d");

    public TriggerDef.WatchedEntersOrAttacks? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Whenever + ControlledCommander + Verb
            ? new(TriggerPlayer.You, new ObjectFilter.IsCommander()) : null;

    public string Render(TriggerDef.WatchedEntersOrAttacks node, IRenderer renderer) => Subject(node) is { } subject ? Whenever + subject + Verb : throw new InvalidOperationException("This event has no proved printed subject.");

    internal static string? Subject(TriggerDef.WatchedEntersOrAttacks node) =>
        node is { Whose: TriggerPlayer.You, What: ObjectFilter.IsCommander } ? ControlledCommander
        : null;
}
