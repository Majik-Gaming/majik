using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An entry's intervening condition about the names of the object that entered (CR 603.4, 201.2a).</summary>
public sealed class EntrantHasNoNamesakeFamily : INodeFamily<ConditionDef.EntrantHasNoNamesake>
{
    private const string Printed = "It doesn't have the same name as another creature you control or a creature card in your graveyard";

    public string Id => "condition.entrant-has-no-namesake";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.EntrantHasNoNamesake);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 201.2a", "CR 400.7", "CR 603.4", "CR 608.2h"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.EntrantHasNoNamesake? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.EntrantHasNoNamesake() : null;

    public string Render(ConditionDef.EntrantHasNoNamesake node, IRenderer renderer) => Printed;
}
