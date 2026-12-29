using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed class CitysBlessingConditionFamily : INodeFamily<ConditionDef.CitysBlessing>
{
    private const string Words = "You have the city's blessing";

    public string Id => "condition.citys-blessing";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.CitysBlessing);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 702.131c", "CR 702.131d"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360843754",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.CitysBlessing? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Words ? new() : null;

    public string Render(ConditionDef.CitysBlessing node, IRenderer renderer) => Words;
}
