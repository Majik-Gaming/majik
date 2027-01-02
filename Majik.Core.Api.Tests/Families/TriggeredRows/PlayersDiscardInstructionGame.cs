using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PlayersDiscardInstructionGame : TriggerInstructionGame
{
    internal override string Id => "players-discard";
    internal override IReadOnlyList<string> Words =>
        ["each player discards two cards", "each opponent discards a card", "target player discards two cards",
            "target opponent discards a card", "that player discards a card", "defending player discards a card"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("that player ", StringComparison.Ordinal) ? at.NoNamedPlayer(head)
        : words.StartsWith("defending player ", StringComparison.Ordinal) && at is not (SelfAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame)
            && !(at is BlockChangeEventGame && BlockChangeEventGame.NamesDefender(head))
            ? "CR 508.5: this event does not identify a defending player." : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        DiscardInstructionGame.FillHands(game);
        if (DiscardInstructionGame.Read(words) is not { Targets: true }) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) =>
        at is ObjectAttackEventGame && words.StartsWith("defending player ", StringComparison.Ordinal)
            ? DiscardInstructionGame.Read(words)!.Watch(game, you, ObjectAttackEventGame.Defends(game, you, head))
            : at is SelfCombatDamageEventGame && words.StartsWith("that player ", StringComparison.Ordinal)
                && SelfCombatDamageEventGame.HasMyriad(source)
            ? DiscardInstructionGame.Read(words)!.Watch(game, you, InstructionGame.Opponent(game, you), includesMyriadCopies: true)
            : Watch(game, you, source, words);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        DiscardInstructionGame.Read(words)!.Watch(game, you, InstructionGame.Opponent(game, you));
}
