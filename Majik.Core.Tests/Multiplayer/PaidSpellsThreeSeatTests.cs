using Majik.Core.CardData;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PaidSpellsThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Brush with Death", 2, OpponentWordings.TargetOpponent)]
    public async Task BuybackCanTargetTheThirdPlayerWithoutDrainingTheOtherOpponent()
    {
        using var game = new TestGame(carol: new());
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await CastPaid(game, "Brush with Death");
        Assert.Equal(new[] { 22, 20, 18 }, game.Players.Select(player => player.LifeTotal));
    }

    [Theory]
    [ThreeSeatCase("Evincar's Justice", 2, OpponentWordings.EachPlayer, 2, -1)]
    [ThreeSeatCase("Wail of the Nim", 1, OpponentWordings.EachPlayer, 1, 1, ModeArgument = 1)]
    public async Task ThePaidSpellDamagesAllThreePlayers(string name, int damage, int mode)
    {
        using var game = new TestGame(carol: new());
        if (mode >= 0) game.Script(game.Alice).QueueModes(mode, 0);
        await CastPaid(game, name);
        Assert.All(game.Players, player => Assert.Equal(20 - damage, player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Temporal Cascade", 1, OpponentWordings.EachPlayer, 1, 2)]
    public async Task AllThreePlayersShuffleBeforeDrawingSeven()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 6)]);
        using var game = new TestGame(seat, seat, seat);
        foreach (var player in game.Players)
        {
            game.Place(player, "Opt", ZoneType.Hand);
            game.Place(player, "Island", ZoneType.Graveyard);
        }
        game.Script(game.Alice).QueueModes(1, 0);
        await CastPaid(game, "Temporal Cascade");

        Assert.All(game.Players, player =>
        {
            Assert.Equal(7, player.Zones.Hand.Count);
            Assert.Equal(1, player.Zones.Library.Count);
            Assert.DoesNotContain(player.Zones.Graveyard.GetCards(), card => card.Name == "Island");
            var available = player.Zones.Hand.GetCards().Concat(player.Zones.Library.GetCards());
            Assert.Contains(available, card => card.Name == "Opt");
            Assert.Contains(available, card => card.Name == "Island");
        });
    }

    private static async Task CastPaid(TestGame game, string name)
    {
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "10UUUBBBB");
        var way = Assert.Single(CastOptions.Candidates(you, game.Context()),
            candidate => ReferenceEquals(candidate.Card, card) && candidate.HasOptionalPrice);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AdditionalCosts: way.Additional)));
        await game.ResolveAsync();
    }
}
