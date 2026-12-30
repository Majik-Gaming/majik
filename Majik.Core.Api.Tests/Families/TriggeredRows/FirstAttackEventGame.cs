namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever this creature attacks for the first time each turn" (CR 508.3a, 603.2): the attack of the source is
/// played as for every attack; a second attack of the turn is <c>DrawCycleAttackCardsInAGameTests</c>.</summary>
internal sealed class FirstAttackEventGame : SelfAttackEventGame
{
    internal override string Id => "first-attack";

    // These rows hold their instruction after every attack, not only the first of a turn.
    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then.Id is "attack-reveal-first-land" or "reveal-top-cast" or "sacrifice-unless" or "share-keywords"
            || then.Id == "reveal-top-and-place" && words.Contains("onto the battlefield", StringComparison.Ordinal)
            || then.Id == "where-x" && words.Contains("land cards from your hand", StringComparison.Ordinal)
            ? "CR 508.3a: the instruction's games play it after every attack." : null;

    internal override IReadOnlyList<string> Heads => ["Whenever this creature attacks for the first time each turn"];
}
