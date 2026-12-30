using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    // Conditions that ask the source controller's public facts (CR 109.5, 611.3a).
    private static bool AsksOnlyPlayerFacts(ConditionDef condition) =>
        condition.AsksOnlyPlayers && condition.AsFilter().ReadsOnlyPlayerFacts;
}
