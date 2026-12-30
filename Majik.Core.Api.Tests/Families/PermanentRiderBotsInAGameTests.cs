using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Both bots choose the permanent for the tap and stun together.")]
public sealed class PermanentRiderBotsInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Alchemax Slayer-Bots", false)]
    [InlineData("Alchemax Slayer-Bots", true)]
    [InlineData("Impede Momentum", false)]
    [InlineData("Impede Momentum", true)]
    [InlineData("Tranquilize", false)]
    [InlineData("Tranquilize", true)]
    public async Task EitherBotCanStunTheBiggerThreatEvenThoughItIsTapped(string name, bool client)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 643, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? BotSeat.Create(player, "Default", 643, "heuristic") : new HeuristicBotAgent());
        var threat = (Permanent)game.Place(game.Players[^1], "Colossal Dreadmaw");
        threat.Tap();
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice, turn: 2);
        var triggered = name == "Alchemax Slayer-Bots";
        if (triggered) await game.EnterAsync(game.Alice, name);
        else
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, "1U");
            Assert.True(await game.CastAsync(game.Alice, spell));
        }
        await game.ResolveAsync();

        Assert.Equal(triggered ? 1 : 3, threat.Counters.Count(CounterType.Stun));
        Assert.Equal(0, other.Counters.Count(CounterType.Stun));
        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 3).WaitAsync(HangGuard.Bound);
        Assert.True(result.TurnsPlayed > 0);
    }
}
