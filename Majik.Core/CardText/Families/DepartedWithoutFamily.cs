using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed class DepartedWithoutFamily : INodeFamily<ConditionDef.DepartedWithout>
{
    public string Id => "condition.departed-without";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.DepartedWithout);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 506.4", "CR 603.4", "CR 603.10a", "CR 701.21");

    public ConditionDef.DepartedWithout? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        "It wasn't blocking" => new(ConditionDef.DepartureFact.Blocking),
        "It wasn't sacrificed" => new(ConditionDef.DepartureFact.Sacrificed),
        _ => null,
    };

    public string Render(ConditionDef.DepartedWithout node, IRenderer renderer) => node.Fact switch
    {
        ConditionDef.DepartureFact.Blocking => "It wasn't blocking",
        ConditionDef.DepartureFact.Sacrificed => "It wasn't sacrificed",
        _ => throw new ArgumentOutOfRangeException(nameof(node)),
    };
}
