using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.CardText.Families;

/// <summary>Exile one or two cards from your library, with normal permission to play those cards this turn or
/// through the end of your next turn (CR 406, 611.2a, 305.2, 601.2). The cards stay in exile when permission ends.</summary>
public sealed class ExileTopForPlayFamily : INodeFamily<EffectDef.ExileTopForPlay>
{
    private const string OneThisTurn = "exile the top card of your library. You may play that card this turn";
    private const string TwoThisTurn = "exile the top two cards of your library. You may play those cards this turn";
    private const string OneNextTurn = "exile the top card of your library. Until the end of your next turn, you may play that card";
    private const string TwoNextTurn = "exile the top two cards of your library. Until the end of your next turn, you may play those cards";

    public string Id => "effect.exile-top-for-play";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ExileTopForPlay);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 406", "CR 611.2a", "CR 305.2", "CR 601.2"],
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ExileTopForPlay? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        OneThisTurn => new(1),
        TwoThisTurn => new(2),
        OneNextTurn => new(1) { Expiry = ExilePlayExpiry.EndOfYourNextTurn },
        TwoNextTurn => new(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn },
        _ => null,
    };

    public string Render(EffectDef.ExileTopForPlay node, IRenderer renderer) => (node.Count, node.Expiry) switch
    {
        (1, ExilePlayExpiry.EndOfTurn) => OneThisTurn,
        (2, ExilePlayExpiry.EndOfTurn) => TwoThisTurn,
        (1, ExilePlayExpiry.EndOfYourNextTurn) => OneNextTurn,
        (2, ExilePlayExpiry.EndOfYourNextTurn) => TwoNextTurn,
        _ => throw new InvalidOperationException($"{Id} does not write {node}."),
    };
}
