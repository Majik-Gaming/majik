using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LoseLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lose-life";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("that player loses", StringComparison.Ordinal) || words.StartsWith("they lose", StringComparison.Ordinal)
            ? at.NoNamedPlayer(head)
            : words == "target opponent loses that much life" ? at is LifeGainEventGame ? null : "CR 119.9: this uses the life gained."
            : words == "you lose that much life" ? at.NoDamageAmount(head) : null;

    internal override IReadOnlyList<string> Words => ["each opponent loses 1 life", "you lose 2 life", "that player loses 1 life",
        "they lose 2 life", "target player loses 2 life", "target opponent loses 3 life", "each player loses 3 life",
        "target opponent loses that much life", "you lose that much life"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!new InstructionGame(Fixed(words, 1)).TargetsPlayer) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    // "That player" is the drawer or the player hit, the last opponent in both events (CR 603.2).
    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words.Contains("that much life", StringComparison.Ordinal))
        {
            var recipient = words.StartsWith("target ", StringComparison.Ordinal) ? InstructionGame.Opponent(game, you) : you;
            var amount = HitDamage(game, source);
            var check = Life(game, seat => seat == recipient ? -amount : 0);
            return times => check(times > 0 ? 1 : 0);
        }
        var instruction = new InstructionGame(words);
        var named = instruction.TargetsPlayer || words.StartsWith("that player", StringComparison.Ordinal)
            || words.StartsWith("they", StringComparison.Ordinal) ? InstructionGame.Opponent(game, you) : null;
        return instruction.Watch(game, you, source, named);
    }

    private static string Fixed(string words, int amount) =>
        words.Replace("that much", amount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
