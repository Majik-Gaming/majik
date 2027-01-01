using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"that spell or ability's controller sacrifices a land of their choice" (CR 603.2, 701.21a): whoever aimed loses
/// a land each time, and nobody else does.</summary>
internal sealed class PlayerSacrificesInstructionGame : TriggerInstructionGame
{
    private const string Land = "that spell or ability's controller sacrifices a land of their choice";

    internal override string Id => "player-sacrifices";

    internal override IReadOnlyList<string> Words => [Land];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfBecomesTargetEventGame ? null : "CR 603.2: only a targeting event names the spell or ability's controller.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 3; i++) game.Place(seat, "Plains");
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Lands(game, game.Players.Last(seat => seat != you));

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head,
        string words) => head == SelfBecomesTargetEventGame.Friendly ? Lands(game, you) : Watch(game, you, source, words);

    private static Action<int> Lands(TestGame game, Player aimer)
    {
        var before = game.Players.Select(seat => (Seat: seat, Count: Count(seat))).ToArray();
        return times => Assert.All(before, entry => Assert.Equal(entry.Count - (entry.Seat == aimer ? times : 0), Count(entry.Seat)));
    }

    private static int Count(Player seat) =>
        seat.Zones.Battlefield.CardsView.Count(card => ((Card)card).HasType(CardType.Land));
}
