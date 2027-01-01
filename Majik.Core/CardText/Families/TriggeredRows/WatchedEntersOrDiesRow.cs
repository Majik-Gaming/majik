using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class WatchedEntersOrDiesRow : WatchedTriggerEventRow<TriggerDef.WatchedEntersOrDies>
{
    internal const string Name = "watched-entry-or-death";
    internal override string Id => Name;

    // A death names a battlefield object for reads of its last known information (CR 608.2h).
    // An instruction cannot change that object after it died (CR 400.7).
    // CR 111.10i, 603.6a: the entry half sees no Incubator where only a creature is watched; its later death is another event.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | (trigger is TriggerDef.WatchedEntersOrDies watched && WatchedEntryRow.NamesCreature(watched.What)
            ? TriggerOffer.NoIncubator : TriggerOffer.None);

    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.WatchedEntersOrDies(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true)];

    protected override string? SourceIn(TriggerDef.WatchedEntersOrDies trigger, DefinitionSourceWriter writer) =>
        writer.Filter(trigger.What) is { } filter
            ? $"new TriggerDef.WatchedEntersOrDies(TriggerPlayer.{trigger.Whose}, {filter}, {(trigger.Another ? "true" : "false")})"
            : null;
}

/// <summary>One firing for either half of "another creature you control enters or dies" (CR 603.6a, 603.10a, 700.4).</summary>
public sealed class WatchedEntersOrDiesTriggerFamily : INodeFamily<TriggerDef.WatchedEntersOrDies>
{
    private const string Whenever = "Whenever ";
    private const string Verb = " enters or dies";

    public string Id => "trigger.watched-entry-or-death";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.WatchedEntersOrDies);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.6a", "CR 603.10a", "CR 700.4");

    public TriggerDef.WatchedEntersOrDies? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith(Whenever, StringComparison.Ordinal) && phrase.Text.EndsWith(Verb, StringComparison.Ordinal)
        && phrase.Text.Length > Whenever.Length + Verb.Length
        && PermanentPhrase.Read(phrase.Text[Whenever.Length..^Verb.Length], phrase.Card, plural: false, either: true) is { } noun
            ? new(noun.Whose, noun.What, noun.Another) : null;

    public string Render(TriggerDef.WatchedEntersOrDies node, IRenderer renderer) => Whenever + HeadOf(node);

    internal static string HeadOf(TriggerDef.WatchedEntersOrDies node) =>
        (PermanentPhrase.Print(new(node.What, node.Whose, node.Another), plural: false, either: true)
            ?? throw new InvalidOperationException("The watched event needs a printed subject.")) + Verb;
}
