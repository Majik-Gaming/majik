using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One or more cards leaving your graveyard in one move (CR 603.2c, 603.10a). The cards have gone, so it offers
/// the source and nothing about them.</summary>
internal sealed class GraveyardDepartureRow : WatchedTriggerEventRow<TriggerDef.YourGraveyardDepartures>
{
    internal override string Id => "graveyard-departures";
    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.YourGraveyardDepartures(Seq.Of(CardType.Artifact, CardType.Creature))];

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;

    // Taking a card out of the graveyard is a departure of its own (CR 603.2): no game plays that chain yet.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) => TakesFromIt(effect);

    private static bool TakesFromIt(EffectDef effect) =>
        effect is EffectDef.MillThenTake or EffectDef.ReturnFromGraveyard
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(TakesFromIt)
        || effect is EffectDef.Instructions joined && joined.Steps.Any(TakesFromIt)
        || effect is EffectDef.Conditional conditional && TakesFromIt(conditional.Then);

    protected override string SourceIn(TriggerDef.YourGraveyardDepartures trigger, DefinitionSourceWriter writer)
    {
        var types = string.Join(", ", trigger.Types.Select(type => $"CardType.{type}"));
        return writer.Using("Majik.Core.Cards.Types",
            $"new TriggerDef.YourGraveyardDepartures({(trigger.Types.Count == 0 ? "default" : $"Seq.Of({types})")})");
    }
}

/// <summary>"Whenever one or more artifact and/or creature cards leave your graveyard". The other wordings of this event
/// are not read yet.</summary>
public sealed class YourGraveyardDeparturesTriggerFamily : INodeFamily<TriggerDef.YourGraveyardDepartures>
{
    private const string Start = "Whenever one or more ";
    private const string AndOr = " and/or ";
    private const string End = " cards leave your graveyard";

    public string Id => "trigger.graveyard-departures";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.YourGraveyardDepartures);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2c", "CR 603.10a");

    public TriggerDef.YourGraveyardDepartures? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)
            || text.Length <= Start.Length + End.Length)
            return null;
        var kinds = text[Start.Length..^End.Length].Split(AndOr);
        return kinds is [var first, var second] && Type(first) is { } one && Type(second) is { } other && one != other
            ? new(Seq.Of(one, other))
            : null;
    }

    public string Render(TriggerDef.YourGraveyardDepartures node, IRenderer renderer) => node.Types is [var one, var other]
        ? $"{Start}{Word(one)}{AndOr}{Word(other)}{End}"
        : throw new InvalidOperationException($"{Id} does not write {node}.");

    private static string Word(CardType type) => type.ToString().ToLowerInvariant();

    private static CardType? Type(string word) =>
        Enum.GetValues<CardType>().Cast<CardType?>().FirstOrDefault(type => Word(type!.Value) == word);
}
