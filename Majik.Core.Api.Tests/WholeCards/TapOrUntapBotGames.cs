using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[OwnCardRows("Seeded four-seat games exercise both bot implementations through the new resolution prompt.")]
public sealed class TapOrUntapBotGames
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TwiddleClearsALethalAttackAndDeclinesWhenTheBlockerTapsInResponse(bool desktop, int seats)
    {
        foreach (var replies in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var attacker = Put(game, you, "Hill Giant");
            var blocker = Put(game, foe, "Grizzly Bears");
            Put(game, foe, "Island").Tap();
            foe.SetLifeTotal(3);
            game.SetTurn(you, StepStateType.DeclareAttackers);
            LiveAttack.Declare(you, foe, attacker);
            attacker.Tap();
            var card = game.Place(you, "Twiddle", ZoneType.Hand);
            game.AddMana(you, "U");
            var bot = SeatBot(game, desktop);
            var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, action.Card);
            Assert.True(await game.ActAsync(you, action));

            if (replies)
            {
                var response = game.Place(foe, "Twiddle", ZoneType.Hand);
                game.AddMana(foe, "U");
                game.Script(foe).QueueChoice(_ => ["Tap"]);
                Assert.True(await game.CastAsync(foe, response, blocker));
            }
            await game.ResolveAsync();
            Assert.True(blocker.IsTapped);
            Assert.Equal(ZoneType.Graveyard, card.Zone);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwiddleIsHeldIfOnlyAnOpponentsSpentLandIsAvailable(bool desktop)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        Put(game, game.Players[^1], "Island").Tap();
        var spell = game.Place(game.Alice, "Twiddle", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var bot = SeatBot(game, desktop);
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PuppeteerReadiesABlockerAndTeardropKeepsTheOnlyBlocker(bool desktop)
    {
        foreach (var name in new[] { "Puppeteer", "Teardrop Kami" })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
            var you = game.Alice;
            var foe = game.Players[^1];
            var source = Put(game, you, name);
            var blocker = Put(game, you, name == "Teardrop Kami" ? "Grizzly Bears" : "Hill Giant");
            blocker.Tap();
            var attacker = Put(game, foe, "Hill Giant");
            attacker.Tap();
            you.SetLifeTotal(3);
            game.SetTurn(foe, StepStateType.DeclareAttackers);
            LiveAttack.Declare(foe, you, attacker);
            game.AddMana(you, "U");
            var bot = SeatBot(game, desktop);
            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (name == "Teardrop Kami")
            {
                Assert.Equal(PriorityAction.Pass, action);
                Assert.True(blocker.IsTapped);
            }
            else
            {
                Assert.IsType<PriorityAction.ActivateAbility>(action);
                Assert.True(await game.ActAsync(you, action));
                await game.ResolveAsync();
                Assert.False(blocker.IsTapped);
            }
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.True(attacker.IsTapped);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnatomistUsesTheCounterWithoutUntappingTheOpposingAttacker(bool desktop)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var foe = game.Players[^1];
        Put(game, you, "Vedalken Anatomist");
        Put(game, you, "Hill Giant");
        var attacker = Put(game, foe, "Hill Giant");
        attacker.Tap();
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, you, attacker);
        game.AddMana(you, "CCU");
        var bot = SeatBot(game, desktop);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(1, attacker.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.True(attacker.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnatomistReadiesABlockerThatSurvivesInsteadOfChumpBlocking(bool desktop)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var anatomist = Put(game, you, "Vedalken Anatomist");
        var spider = Put(game, you, "Giant Spider");
        var attacker = Put(game, foe, "Grizzly Bears");
        spider.Tap();
        attacker.Tap();
        you.SetLifeTotal(2);
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, you, attacker);
        game.AddMana(you, "CCU");

        var bot = SeatBot(game, desktop);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        var ability = Assert.IsAssignableFrom<ActivatedAbility>(game.Services.Stack.Top);
        Assert.Same(spider, Assert.Single(Assert.Single(ability.ChosenTargets!)));
        await game.ResolveAsync();

        Assert.True(anatomist.IsTapped && attacker.IsTapped);
        Assert.False(spider.IsTapped);
        Assert.Equal(1, spider.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.True(spider.GetEffectiveToughness() > attacker.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TricksterSpendsASpareLandAndKeepsANeededOne(bool desktop)
    {
        foreach (var surplus in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
            var you = game.Alice;
            var foe = game.Players[^1];
            var mage = Put(game, you, "Trickster Mage");
            var attacker = Put(game, foe, "Grizzly Bears");
            if (surplus)
                for (var i = 0; i < 3; i++)
                    Put(game, you, "Island").Tap();
            var discard = game.Place(you, "Island", ZoneType.Hand);
            game.SetTurn(foe, StepStateType.BeginningOfCombat);
            game.AddMana(you, "U");
            var bot = SeatBot(game, desktop);

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (surplus)
            {
                Assert.IsType<PriorityAction.ActivateAbility>(action);
                Assert.True(await game.ActAsync(you, action));
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Graveyard, discard.Zone);
                Assert.True(mage.IsTapped && attacker.IsTapped);
            }
            else
            {
                Assert.Equal(PriorityAction.Pass, action);
                Assert.Equal(ZoneType.Hand, discard.Zone);
                Assert.False(mage.IsTapped || attacker.IsTapped);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwiddleWaitsForTheChangeAlreadyOnTheStack(bool desktop)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = Put(game, you, "Hill Giant");
        var blocker = Put(game, foe, "Grizzly Bears");
        foe.SetLifeTotal(3);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        LiveAttack.Declare(you, foe, attacker);
        attacker.Tap();
        var first = game.Place(you, "Twiddle", ZoneType.Hand);
        game.AddMana(you, "UU");
        var bot = SeatBot(game, desktop);

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(first, action.Card);
        Assert.True(await game.ActAsync(you, action));
        var second = game.Place(you, "Twiddle", ZoneType.Hand);
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.True(blocker.IsTapped);
        Assert.Equal(ZoneType.Hand, second.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReejereyPicksTheBestOpposingBlockerAndDeclinesOnAnEmptyOpposingBoard(bool desktop)
    {
        foreach (var guarded in new[] { true, false })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
            var you = game.Alice;
            var foe = game.Players[^1];
            var reejerey = Put(game, you, "Merrow Reejerey");
            var attacker = Put(game, you, "Hill Giant");
            var larger = guarded ? Put(game, foe, "Hill Giant") : null;
            var smaller = guarded ? Put(game, foe, "Grizzly Bears") : null;
            var merfolk = game.Place(you, "Merfolk of the Pearl Trident", ZoneType.Hand);
            game.SetTurn(you, StepStateType.PreCombatMain);
            game.AddMana(you, "U");
            var bot = SeatBot(game, desktop);
            var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(merfolk, action.Card);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, merfolk.Zone);
            Assert.False(reejerey.IsTapped || attacker.IsTapped);
            if (guarded) Assert.True(larger!.IsTapped && !smaller!.IsTapped);
        }
    }

    [Theory]
    [InlineData("Pestermite", false)]
    [InlineData("Bounding Krasis", true)]
    [InlineData("Merrow Reejerey", false)]
    public Task BothBotsPlayTheReleasedCardsThroughAFourSeatGame(string name, bool desktopFirst) =>
        ModalTriggersAndDamageBotGames.Play(name, desktopFirst, 4);

    private static IPlayerAgent SeatBot(TestGame game, bool desktop)
    {
        IPlayerAgent bot = desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }
}
