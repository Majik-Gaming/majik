namespace Majik.Core.Definitions;

/// <summary>"With mana value N or less" / "or greater" (CR 202.3), N a printed number or the announced X (CR 107.3).
/// It is held beside a group's filter and not in it: a filter is constant data and holds no X.</summary>
/// <param name="Value">The bound, evaluated once as the instruction is followed (CR 608.2h).</param>
/// <param name="AtLeast">True for "or greater".</param>
public sealed record ManaValueBound(QuantityDef Value, bool AtLeast) : IDefinitionData;
