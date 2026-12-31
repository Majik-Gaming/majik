using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OpponentDamageInstructionGame : TriggerInstructionGame
{
    internal override string Id => "opponent-damage";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("it ", StringComparison.Ordinal) && !at.ItNamesSourceFor(head)
            ? "CR 603.2: 'it' needs an event that refers to the source." : null;

    internal override IReadOnlyList<string> Words => ["this creature deals 1 damage to each opponent", "it deals 1 damage to each opponent"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
        => new InstructionGame(words).Watch(game, you, source, null);
}
