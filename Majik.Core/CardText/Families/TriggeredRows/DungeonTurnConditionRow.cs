using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Turn history written as an intervening check (CR 603.4, 700.4).</summary>
internal sealed class DungeonTurnConditionRow : TriggerConditionRow
{
    internal override string Id => "dungeon-turn-history";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.LandEnteredUnderYourControl
        or ConditionDef.CountAtLeast
        {
            Negated: false, Minimum: 1, Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.CreatureDeaths },
        };
}

public sealed class HadLandEnterConditionFamily : INodeFamily<ConditionDef.LandEnteredUnderYourControl>
{
    internal const string Words = "You had a land enter the battlefield under your control this turn";
    public string Id => "condition.had-land-enter";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.LandEnteredUnderYourControl);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 110.2", "CR 603.4", "CR 700.4");
    public ConditionDef.LandEnteredUnderYourControl? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Words ? new ConditionDef.LandEnteredUnderYourControl() : null;
    public string Render(ConditionDef.LandEnteredUnderYourControl node, IRenderer renderer) => Words;
}
