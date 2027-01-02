using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("the bots forecast the draw caused by each proposed exchange")]
public sealed class DepartureConditionBotVisibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHiddenHandAndLibraryDoNotChangeTheCounterChoice(bool client)
    {
        var first = await Play("Forest", "Swamp", client);
        var second = await Play("Plains", "Island", client);
        Assert.Equal(first, second);
        Assert.True(first.Reward > 0);
        Assert.Equal(ZoneType.Graveyard, first.Destination);
        Assert.True(first.EnemyWasFirst);
        Assert.Equal(1, first.FriendlyCounters);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task BothBotsBlockWithThePlantWhenItsDeathMakesAKnight(bool client, bool marked, bool exiled)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]));
        var lieutenant = (Permanent)game.Place(game.Alice, "Basri's Lieutenant");
        lieutenant.Tap();
        var plant = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(0, 1, [CardSubtype.Plant]),
            game.Alice, game.Services.Zones);
        if (marked) plant.Counters.Add(CounterType.PlusOnePlusOne);
        if (exiled) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var pays = marked && !exiled;
        Assert.Equal(pays, DepartureWatchValue.WorthChumping(plant, game.Alice));

        game.SetAgent(game.Alice, Bot(game.Alice, client));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        var hits = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Bob);

        Assert.Equal(pays, hits.Any(hit => hit.TargetCard == plant));
        Assert.Equal(pays, game.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == "Knight Token"));
        Assert.Equal(pays ? 20 : 17, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AForcedDrawFromAnEmptyLibraryKeepsTheDuskmageHome(bool marked, bool exiled)
    {
        using var game = new TestGame(alice: new(Deck: []), bob: new(Deck: ["Forest"]));
        var mage = (Permanent)game.Place(game.Alice, "Promising Duskmage");
        if (marked) mage.Counters.Add(CounterType.PlusOnePlusOne);
        if (exiled) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var guard = (Permanent)game.Place(game.Bob, "Durkwood Boars");
        var attacked = new CombatPlan([new(mage, game.Bob)]);
        var lethalDraw = marked && !exiled;

        Assert.Equal(lethalDraw, DepartureWatchValue.BlockLoses(game.Alice, mage, guard));
        Assert.Equal(lethalDraw, DepartureAttacks.KeepHome(game.Alice, attacked).Attackers.Count == 0);
    }

    [Theory]
    [InlineData("Rushing-Tide Zubera", "Durkwood Boars", true, true)]
    [InlineData("Rushing-Tide Zubera", "Hill Giant", false, false)]
    [InlineData("Guildsworn Prowler", "Hill Giant", true, false)]
    [InlineData("Hawkeye, Avenging Archer", "Hill Giant", true, true)]
    [InlineData("Vaultborn Tyrant", "Craw Wurm", true, true)]
    public void CombatForecastAccountsForTheDrawThatTheExchangeWouldCause(
        string name, string foe, bool keepHome, bool refuseBlock)
    {
        using var game = new TestGame(alice: new(Deck: []), bob: new(Deck: ["Forest"]));
        var creature = (Permanent)game.Place(game.Alice, name);
        var guard = (Permanent)game.Place(game.Bob, foe);
        var attack = new CombatPlan([new(creature, game.Bob)]);
        Assert.Equal(keepHome, DepartureAttacks.KeepHome(game.Alice, attack).Attackers.Count == 0);
        Assert.Equal(refuseBlock, DepartureWatchValue.BlockLoses(game.Alice, creature, guard));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AShotThatWouldForceALosingDrawCanHitTheOpponentInstead(bool canDraw)
    {
        using var game = new TestGame(alice: new(Deck: canDraw ? ["Forest"] : []), bob: new(Deck: ["Forest"]));
        var archer = (Permanent)game.Place(game.Alice, "Hawkeye, Avenging Archer");
        var enemy = game.Place(game.Bob, "Memnite");
        var shot = Assert.Single(archer.Abilities.OfType<ActivatedAbility>());
        var aim = TargetedDamageActivationPolicy.AimOf(new PriorityAction.ActivateAbility(shot, []), game.Context(game.Alice));
        Assert.Same(canDraw ? (object)enemy : game.Bob, aim);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task BothBotsCheckTheMandatoryDrawOnEntry(bool client, bool canDraw)
    {
        using var game = new TestGame(alice: new(Deck: canDraw ? ["Forest", "Forest"] : []),
            bob: new(Deck: ["Forest"]), playersGame: true);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var card = game.Place(game.Alice, "Vaultborn Tyrant", ZoneType.Hand);
        game.AddMana(game.Alice, "5GG");
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(canDraw ? ZoneType.Battlefield : ZoneType.Hand, card.Zone);
        Assert.Equal(canDraw ? 1 : 0, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task BothBotsAvoidLosingBeforeTheSphinxDealsCombatDamage(bool client, bool canDraw)
    {
        using var game = new TestGame(alice: new(Deck: canDraw ? ["Forest", "Forest"] : []),
            bob: new(Deck: ["Forest"]));
        var sphinx = (Permanent)game.Place(game.Alice, "Sphinx of False Conclusions");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = new AttackRequest(game.Alice, [sphinx], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var plan = await Bot(game.Alice, client).DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
        Assert.Equal(canDraw ? 1 : 0, plan.Attackers.Count);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void ForcedDrawsAccumulateOnlyAcrossDistinctBlocks(int blockers, int attacks)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]), bob: new(Deck: ["Forest"]));
        var first = (Permanent)game.Place(game.Alice, "Rushing-Tide Zubera");
        var second = (Permanent)game.Place(game.Alice, "Rushing-Tide Zubera");
        for (var i = 0; i < blockers; i++) game.Place(game.Bob, "Durkwood Boars");
        var attack = new CombatPlan([new(first, game.Bob), new(second, game.Bob)]);
        Assert.Equal(attacks, DepartureAttacks.KeepHome(game.Alice, attack).Attackers.Count);
    }

    [Fact]
    public async Task LegalTargetsHaveNoCounterRewardUnderSolemnity()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Blowfly Infestation");
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        leaving.Counters.Add(CounterType.MinusOneMinusOne, 1);
        Assert.True(game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points > 0);
        game.Place(game.Bob, "Solemnity");
        Assert.Equal(0, game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points);
        game.Script(game.Alice).OtherTargets = prompt =>
        {
            Assert.Contains(target, prompt.LegalCandidates);
            return [target];
        };

        DiesDrawProof.Kill(game, leaving);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(0, target.Counters.Count(CounterType.MinusOneMinusOne));
    }

    private static async Task<(double Reward, ZoneType Destination, bool EnemyWasFirst, int FriendlyCounters)> Play(string hand, string library, bool client)
    {
        const int seed = 271;
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]),
            bob: new(Deck: [library, library]), seed: seed);
        game.Place(game.Bob, hand, ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        game.Place(game.Alice, "Blowfly Infestation");
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Bob, "Memnite");
        leaving.Counters.Add(CounterType.MinusOneMinusOne, 1);

        var targets = new List<ICard>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added => targets.Add(added.Target));
        var reward = game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points;
        DiesDrawProof.Kill(game, leaving);
        await game.ResolveAsync();
        return (reward, enemy.Zone, targets.First() == enemy, ally.Counters.Count(CounterType.MinusOneMinusOne));
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 271, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
