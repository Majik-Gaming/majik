using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"An opponent controls more lands than you" (CR 102.2, 109.5).</summary>
public sealed class MoreLandsConditionFamily : INodeFamily<ConditionDef.AnOpponentControlsMoreLands>
{
    private const string Printed = "An opponent controls more lands than you";

    public string Id => "condition.opponent-more-lands";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.AnOpponentControlsMoreLands);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 603.4");

    public ConditionDef.AnOpponentControlsMoreLands? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new() : null;

    public string Render(ConditionDef.AnOpponentControlsMoreLands node, IRenderer renderer) => Printed;
}

/// <summary>CR 603.4. One opponent with more lands is enough, asked again as the ability resolves.</summary>
internal sealed class MoreLandsConditionRow : TriggerConditionRow
{
    internal override string Id => "opponent-more-lands";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.AnOpponentControlsMoreLands;
}
