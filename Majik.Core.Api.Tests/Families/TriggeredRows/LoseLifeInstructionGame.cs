using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LoseLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lose-life";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("that player loses", StringComparison.Ordinal) || words.StartsWith("they lose", StringComparison.Ordinal)
            ? at.NoNamedPlayer(head) : null;

    internal override IReadOnlyList<string> Words => ["each opponent loses 1 life", "you lose 2 life", "that player loses 1 life", "they lose 2 life"];

    // "That player" is the drawer or the player hit, the last opponent in both events (CR 603.2).
    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var named = words.StartsWith("that player", StringComparison.Ordinal) || words.StartsWith("they", StringComparison.Ordinal)
            ? game.Players.Last(seat => seat != you) : null;
        var amount = words.Contains(" 2 ", StringComparison.Ordinal) ? 2 : 1;
        return Life(game, seat => named is not null ? seat == named ? -amount : 0
            : (seat == you) == words.StartsWith("you", StringComparison.Ordinal) ? -amount : 0);
    }
}
