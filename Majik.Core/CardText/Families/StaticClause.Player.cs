using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    /// <summary>Conditions that ask the source controller's public facts (CR 109.5, 611.3a).</summary>
    internal static ConditionDef? ReadPlayerCondition(string words) =>
        ReadCondition(words, null) is { AsksOnlyPlayers: true } condition && condition.AsFilter().ReadsOnlyPlayerFacts ? condition : null;
}
