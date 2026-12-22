using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control your commander" (CR 903.3): the commander is one you own.</summary>
public sealed class YouControlYourCommanderFamily : INodeFamily<ConditionDef.YouControlYourCommander>
{
    private const string Printed = "You control your commander";

    public string Id => "condition.you-control-your-commander";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControlYourCommander);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 903.3"],
        Item = ConditionalSelfStaticFamily.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControlYourCommander? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new ConditionDef.YouControlYourCommander() : null;

    public string Render(ConditionDef.YouControlYourCommander node, IRenderer renderer) => Printed;
}
