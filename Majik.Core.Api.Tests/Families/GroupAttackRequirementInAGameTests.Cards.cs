using System.Collections.Immutable;
using Majik.Core.Api.Tests.NodePilot;
using WholeCardGame = Majik.Core.Api.Tests.WholeCards.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupAttackRequirementInAGameTests
{
    [Fact]
    public async Task OnlyTheOpposingTeamIsRequiredToAttack()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        Put(game, game.Alice, "Angler Turtle");
        var teammate = Put(game, game.Bob, "Grizzly Bears");
        var opponent = Put(game, game.Carol, "Hill Giant");

        Assert.Empty(Request(game, game.Bob).MustAttack);
        Assert.Equal([opponent], Request(game, game.Carol).MustAttack);
        game.Script(game.Bob).QueueAttackers(CombatPlan.None);
        await game.PlayOnAsync(game.Bob, 2, 2);
        Assert.False(teammate.IsTapped);

        game.Script(game.Carol).QueueAttackers(new CombatPlan([new(opponent, game.Alice)]));
        await game.PlayOnAsync(game.Carol, 3, 3);
        Assert.Equal(17, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BloodshedFeverRequiresOnlyTheCreatureItCurrentlyEnchants(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        game.SetTurn(game.Bob);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Bob, "Bloodshed Fever", "R", first);
        await game.ResolveAsync();
        Assert.Same(first, aura.AttachedTo);
        Assert.Equal([first], Request(game, game.Alice).MustAttack);

        aura.AttachTo(second);
        Assert.Equal([second], Request(game, game.Alice).MustAttack);
        game.Script(game.Alice).QueueAttackers(Request(game, game.Alice).Repair(CombatPlan.None));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.False(first.IsTapped);
        Assert.True(second.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task EachReleasedCardPassesStrictAdmissionAndAllPrintedLinesPlay(int seats)
    {
        string[] names = ["Angler Turtle", "Bloodshed Fever"];
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: names), playersGame: true);
        Assert.All(game.Alice.Zones.Library.GetCards(), c => Assert.True(CardImplementation.IsPlayable(c, out var why), why));
        foreach (var name in names)
        {
            if (seats == 4)
            {
                await WholeCardGame.PlayAtFourSeats(name);
                continue;
            }
            var played = await WholeCardGame.Play(name);
            Assert.True(played.ByFamily + played.ByOwnTest >= 2, name);
        }
    }
}
