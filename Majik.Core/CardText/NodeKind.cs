namespace Majik.Core.CardText;

/// <summary>The kind of typed node a family reads (line-shape proof design 4.2). It decides what
/// a proof's <c>Arrange</c> and <c>Check</c> must show.</summary>
public enum NodeKind
{
    Filter,
    Cost,
    Trigger,
    Condition,
    Effect,
    /// <summary>A whole number an instruction fixes as it resolves (CR 608.2h): "2" of "2 damage", "3" of "3 life". The kind a
    /// computed amount ("the number of ...") is read in as well, so no effect that takes an amount changes for one.</summary>
    Quantity,

    /// <summary>A signed change to a number ("+2", "-1", "+X"): the printed form of a power or toughness change (CR 613.4c).</summary>
    Modifier,
    Duration,
    Keyword,

    /// <summary>A whole-line family (4.5): the phrase is the line and the node is the whole ability.</summary>
    Ability,
}
