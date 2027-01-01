using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class CoinFlipBotsInAGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BotsCallTwoThousandFlipsWithoutPredictingThePublicCoin()
    {
        const int flipsPerSeat = 1_000;
        const int seed = 705;
        var seat = new TestSeat(Life: 3 * flipsPerSeat + 1);
        using var game = new TestGame(seat, seat, seed: seed);
        var publicRandom = new GameRandom(seed);
        using (game.Game.EnterScope())
            foreach (var player in game.Players)
                GameRandomRegistry.Set(player, publicRandom);
        game.Place(game.Alice, "Mana Crypt");
        game.Place(game.Bob, "Mana Crypt");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", seed: 1, strategy: "mcts"));
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Midrange", seed: 2));
        var flips = game.Record<CoinFlippedEvent>();

        for (var i = 0; i < flipsPerSeat; i++)
            foreach (var player in game.Players)
            {
                game.SetTurn(player);
                await game.BeginStepAsync(StepStateType.Upkeep);
            }

        Assert.Equal(2 * flipsPerSeat, flips.Count);
        var expected = new GameRandom(seed);
        for (var i = 0; i < flips.Count; i++)
        {
            var flip = flips[i];
            Assert.Same(game.Players[i % 2], flip.Flipper);
            Assert.NotNull(flip.Call);
            Assert.Equal(expected.FlipCoin() ? CoinFace.Heads : CoinFace.Tails, flip.Face);
            Assert.Equal(flip.Call == flip.Face, flip.Won);
        }
        var won = flips.Count(flip => flip.Won == true);
        output.WriteLine($"{won:N0} of {flips.Count:N0} calls won.");
        Assert.InRange(won, 900, 1100);
    }

    [Theory, InlineData(705), InlineData(706)]
    public async Task ThreeCoinCardsAreCastInASeededFourSeatGame(int seed)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        using var game = new TestGame(library, library, library, seed, dave: library, playersGame: true);
        var pile = game.Place(game.Alice, "Boompile", ZoneType.Hand);
        var stitch = game.Place(game.Bob, "Stitch in Time", ZoneType.Hand);
        var crypt = game.Place(game.Carol, "Mana Crypt", ZoneType.Hand);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? BotSeat.Create(seat, "Midrange", seed + i)
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Forest", "Island", "Mountain" }) game.Place(seat, land);
            game.Place(seat, "Grizzly Bears");
        }
        game.Place(game.Players[3], "Colossal Dreadmaw");

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var flips = game.Record<CoinFlippedEvent>();
        var end = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);

        Assert.All(new[] { pile, stitch, crypt }, card =>
            Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Contains(flips, flip => flip.Flipper == game.Alice);
        Assert.Contains(flips, flip => flip.Flipper == game.Bob);
        Assert.Equal(4, end.Standing.Rows.Count);
        Assert.Empty(faults.Faults);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseTheSweepFromBehindAndKeepTheirOwnBetterBoard(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        await Sweep(client, behind: true, seed: 705);
        await Sweep(client, behind: false, seed: 705);
        if (seats == 4) await Sweep(client, behind: true, seed: 706);
    }

    private static async Task Sweep(bool client, bool behind, int seed)
    {
        using var game = new TestGame(seed: seed);
        var pile = game.Place(game.Alice, "Boompile", ZoneType.Hand);
        var (ahead, trailing) = behind ? (game.Bob, game.Alice) : (game.Alice, game.Bob);
        game.Place(trailing, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(ahead, "Colossal Dreadmaw");
        var flips = game.Record<CoinFlippedEvent>();
        game.AddMana(game.Alice, "CCCC");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Contains(pile.Zone, new[] { ZoneType.Battlefield, ZoneType.Graveyard });
        Assert.Equal(behind ? 1 : 0, flips.Count);
        if (behind) Assert.Same(game.Alice, flips[0].Flipper);
    }

    [Theory, InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task AThreeLifeBotDoesNotPayItsLastLifeForTheFlip(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Life: 3), seed: 705);
        var swindler = (Majik.Core.Cards.Permanent)game.Place(game.Alice, "Tavern Swindler", ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var flips = game.Record<CoinFlippedEvent>();
        game.AddMana(game.Alice, "CB");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, swindler.Zone);
        swindler.ClearSummoningSickness();
        await game.ResolveAsync();

        Assert.Equal(3, game.Alice.LifeTotal);
        Assert.False(swindler.IsTapped);
        Assert.Empty(flips);
    }

    [Theory, InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task BothBotsCastTheSpellThatCanGiveAnExtraTurn(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 705);
        var spell = game.Place(game.Alice, "Stitch in Time", ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Colossal Dreadmaw");
        var flips = game.Record<CoinFlippedEvent>();
        game.AddMana(game.Alice, "CUR");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Same(game.Alice, Assert.Single(flips).Flipper);
    }
}
