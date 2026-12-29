using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class KeepPermanentBotGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpareIslandKeepsDrifterIlDal(bool clientBot)
    {
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        var source = game.Place(you, "Drifter il-Dal");
        var island = (Permanent)game.Place(you, "Island");
        game.SetAgent(you, clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent());
        game.SetTurn(you);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(island.IsTapped);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData("Archway Commons", false)]
    [InlineData("Archway Commons", true)]
    [InlineData("Acridian", false)]
    [InlineData("Acridian", true)]
    public async Task FourBotsPlayThroughTheOffer(string name, bool clientBot)
    {
        const int seed = 348819523;
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 14), .. Enumerable.Repeat("Grizzly Bears", 10)]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        var source = name == "Archway Commons" ? await game.EnterAsync(you, name) : game.Place(you, name);
        foreach (var player in game.Players)
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(player, "Default", seed, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(player, bot);
        }
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.PlayFromStartAsync(turns: 5);

        Assert.Empty(faults.Faults);
        Assert.Single(resolved.Select(e => e.StackObject).OfType<TriggeredAbility>(), ability => ability.Source == source);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    // CR 118.12a. The land arrives tapped, so only another source pays for it.
    [Theory]
    [InlineData(false, false, "Forest", "Forest")]
    [InlineData(false, false, "Forest", "Rupture Spire", "Forest")]
    [InlineData(false, false, null, "Rupture Spire")]
    [InlineData(false, true, "Rupture Spire", "Rupture Spire")]
    [InlineData(true, false, "Forest", "Forest")]
    [InlineData(true, false, "Forest", "Rupture Spire", "Forest")]
    [InlineData(true, false, null, "Rupture Spire")]
    [InlineData(true, true, "Rupture Spire", "Rupture Spire")]
    public async Task ABotHoldsALandItCannotPayFor(bool clientBot, bool hasMana, string? played, params string[] hand)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, seat, playersGame: true);
        var you = game.Alice;
        if (hasMana) game.Place(you, "Mountain");
        foreach (var name in hand) game.Place(you, name, ZoneType.Hand);
        foreach (var player in game.Players)
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(player, "Default", 1, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(player, bot);
        }

        await game.PlayOnAsync(you, 1, 1);

        Assert.Equal(played, you.Zones.Battlefield.CardsView.SingleOrDefault(card => card.Name != "Mountain")?.Name);
        Assert.Equal(played is null ? 0 : 1, hand.Length - you.Zones.Hand.CardsView.Count);
        Assert.Empty(you.Zones.Graveyard.CardsView);
    }
}
