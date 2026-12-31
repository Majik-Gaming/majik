using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedCombatReleaseRulesTests
{
    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(2, 1, true)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1, false)]
    public async Task SpiderMobileCountsSpidersAsEachCombatTriggerResolves(int seats, int half, bool addSpider)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var mobile = (Permanent)game.Place(you, "Spider-Mobile");
        var spider = game.Place(you, new Creature("Early Spider", "{G}", 1, 2, subtypes: [CardSubtype.Spider]));
        game.Place(game.Bob, new Creature("Opponent Spider", "{G}", 1, 2, subtypes: [CardSubtype.Spider]));
        Assert.True(mobile.HasEffectiveKeyword("Trample"));

        var combat = new AttacksOrBlocksSelfEventGame();
        await combat.CauseHalf(half, game, you, mobile, combat.Heads[0], () =>
        {
            Assert.Equal((3, 3), (mobile.GetEffectivePower(), mobile.GetEffectiveToughness()));
            game.Leave(spider, ZoneType.Exile);
            if (addSpider)
            {
                game.Place(you, new Creature("First late Spider", "{G}", 1, 2, subtypes: [CardSubtype.Spider]));
                game.Place(you, new Creature("Second late Spider", "{G}", 1, 2, subtypes: [CardSubtype.Spider]));
            }

            // Rule 608.2h: the count uses the current battlefield, including zero.
            return _ =>
            {
                var size = addSpider ? 5 : 3;
                Assert.Equal((size, size), (mobile.GetEffectivePower(), mobile.GetEffectiveToughness()));
            };
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BlackWidowCountsItsControllersGraveyardOnResolutionAndDrainsEveryOpponent(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var target = game.Players[^1];
        var widow = (Permanent)await game.EnterAsync(you, "Black Widow, Daring Operative");
        var top = you.Zones.Library.GetCards().Take(3).ToArray();
        await game.ResolveAsync();
        Assert.Equal(3, top.Length);
        Assert.All(top, milled => Assert.Equal(ZoneType.Graveyard, milled.Zone));
        Assert.True(widow.HasEffectiveKeyword("Menace"));
        widow.ClearSummoningSickness();

        var first = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(widow, target)]));
        var checkedDamage = false;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.Zones.MoveCard(first, ZoneType.Graveyard, ZoneType.Exile);
            Assert.Equal(17, target.LifeTotal);
            checkedDamage = true;
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(you, turn: 1, lastTurn: 1);
        Assert.True(checkedDamage);
        Assert.Equal(20, you.LifeTotal);
        Assert.All(game.Players.Skip(1), foe => Assert.Equal(foe == target ? 16 : 19, foe.LifeTotal));
    }
}
