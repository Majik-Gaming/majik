using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class CompletedDungeonConditionRow : TriggerConditionRow
{
    internal override string Id => "completed-dungeon";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CompletedDungeon;
}

internal sealed class HasInitiativeConditionRow : TriggerConditionRow
{
    internal override string Id => "has-initiative";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.HasInitiative;
}

public sealed class CompletedDungeonConditionFamily : INodeFamily<ConditionDef.CompletedDungeon>
{
    internal const string Words = "You've completed a dungeon";
    public string Id => "condition.completed-dungeon";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.CompletedDungeon);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 309.7", "CR 603.4", "CR 611.3a");
    public ConditionDef.CompletedDungeon? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Words ? new() : null;
    public string Render(ConditionDef.CompletedDungeon node, IRenderer renderer) => Words;
}

public sealed class HasInitiativeConditionFamily : INodeFamily<ConditionDef.HasInitiative>
{
    internal const string Words = "You have the initiative";
    public string Id => "condition.has-initiative";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.HasInitiative);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 727.1", "CR 603.4");
    public ConditionDef.HasInitiative? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Words ? new() : null;
    public string Render(ConditionDef.HasInitiative node, IRenderer renderer) => Words;
}
