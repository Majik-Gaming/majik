using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class MillTriggerInstructionGame : TriggerInstructionGame
{
    internal override string Id => "players-mill";
    internal override IReadOnlyList<string> Words =>
        ["mill two cards", "each player mills a card", "each opponent mills two cards", "target player mills two cards",
            "target opponent mills a card", "that player mills a card", "defending player mills a card"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("that player ", StringComparison.Ordinal) ? at.NoNamedPlayer(head)
        : words.StartsWith("defending player ", StringComparison.Ordinal) && at is not (SelfAttackEventGame or AttachedAttackEventGame)
            ? "CR 508.5: this event does not identify a defending player." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (MillInstructionGame.Read(words)!.Targets) MillInstructionGame.Aim(game, you);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        MillInstructionGame.Read(words)!.Watch(game, you, InstructionGame.Opponent(game, you));

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) =>
        MillInstructionGame.Read(words)!.Watch(game, you, MillInstructionGame.EventRecipient(game, you, head));
}
