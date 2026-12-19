using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Each player has no cards in hand" (CR 402.1): every player still in the game has an empty hand. A condition of an "if" or of
/// "Activate only if ...", read by the live game when it is asked. Only these words: "each opponent", "you have no cards in hand"
/// and "a player" are other conditions.
/// </summary>
public sealed class EachPlayerNoCardsInHandFamily : INodeFamily<ConditionDef.EachPlayerHasNoCardsInHand>
{
    private const string Printed = "Each player has no cards in hand";

    public string Id => "condition.each-player-no-cards-in-hand";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.EachPlayerHasNoCardsInHand);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 402.1", "CR 603.4", "CR 602.5b", "CR 608.2c"],
        Item = "Majik-Gaming/majik#5662",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.EachPlayerHasNoCardsInHand? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.EachPlayerHasNoCardsInHand() : null;

    public string Render(ConditionDef.EachPlayerHasNoCardsInHand node, IRenderer renderer) => Printed;
}
