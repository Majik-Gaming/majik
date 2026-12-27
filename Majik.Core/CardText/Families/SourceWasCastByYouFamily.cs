using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 601.2i, 603.4. The caster of the spell that became the source of an intervening condition.</summary>
public sealed class SourceWasCastByYouFamily : INodeFamily<ConditionDef.SourceWasCastByYou>
{
    private const string Printed = "You cast it";

    public string Id => "condition.source-was-cast-by-you";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceWasCastByYou);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7d", "CR 601.2i", "CR 603.4"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SourceWasCastByYou? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.SourceWasCastByYou() : null;

    public string Render(ConditionDef.SourceWasCastByYou node, IRenderer renderer) => Printed;
}
