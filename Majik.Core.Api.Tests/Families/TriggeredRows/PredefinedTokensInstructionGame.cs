using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PredefinedTokensInstructionGame : TriggerInstructionGame
{
    internal override string Id => "predefined-tokens";

    internal override IReadOnlyList<string> Words => ["create a Treasure token", "you create a Treasure token", "create two Food tokens", "investigate"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var name = words.Contains("Treasure", StringComparison.Ordinal) ? "Treasure Token"
            : words.Contains("Food", StringComparison.Ordinal) ? "Food Token" : "Clue Token";
        int Count(Player seat) => seat.Zones.Battlefield.CardsView.Count(card => card.Name == name);
        var before = game.Players.Select(seat => (seat, Count(seat))).ToArray();
        var each = Number(words);
        return times =>
        {
            foreach (var (seat, had) in before) Assert.Equal(had + (seat == you ? times * each : 0), Count(seat));
        };
    }
}
