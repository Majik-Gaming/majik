using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Checks how different watched instructions affect the attack forecast for each defending seat.")]
public sealed class ObjectAttackInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Caltrops", 1)]
    public async Task CaltropsHitsEachDeclaredAttackerButNoCreaturePutAttacking(int seats)
    {
        using var game = Seats(seats);
        var source = game.Place(game.Bob, "Caltrops");
        var garrison = (Permanent)game.Place(game.Alice, "Hanweir Garrison");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        garrison.ClearSummoningSickness();
        bear.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(garrison, game.Bob), new(bear, game.Players[^1])]));
        var damage = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        var hits = damage.Where(hit => hit.SourceCard == source).ToArray();
        Assert.Equal(2, hits.Length);
        Assert.Contains(hits, hit => hit.TargetCard == garrison && hit.Amount == 1);
        Assert.Contains(hits, hit => hit.TargetCard == bear && hit.Amount == 1);
        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.Count(permanent => permanent.Name == "Human Token"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Blood Reckoning", 1)]
    [Validates("Hissing Miasma", 1)]
    [Validates("Revenge of Ravens", 1)]
    public async Task LifeLossFindsTheAttackerControllerAndEachPrintedSide(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var actor = game.Bob;
        game.Place(you, "Blood Reckoning");
        game.Place(you, "Hissing Miasma");
        game.Place(you, "Revenge of Ravens");
        var walker = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 4).Build(), you));
        var first = Bear(game, actor);
        var second = Bear(game, actor);
        var third = Bear(game, actor);
        game.SetTurn(actor, StepStateType.DeclareAttackers);
        var thief = seats == 4 ? game.Players[^1] : actor;
        var foeLife = actor.LifeTotal;
        var ourLife = you.LifeTotal;
        var thiefLife = thief.LifeTotal;

        await DefendingPlayerDamageInAGameTests.Declare(game, actor, (first, you), (second, walker),
            (third, seats == 4 ? game.Carol : walker));
        await DefendingPlayerDamageInAGameTests.Announce(game, actor);
        first.ChangeController(thief);
        await game.ResolveAsync();

        Assert.Equal(ourLife + (seats == 4 ? 2 : 3), you.LifeTotal);
        Assert.Equal(foeLife - (seats == 4 ? 2 : 7), actor.LifeTotal);
        if (seats == 4) Assert.Equal(thiefLife - 3, thief.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Campaign of Vengeance", 1)]
    [Validates("Gleam of Battle", 1)]
    [Validates("Righteous Cause", 1)]
    public async Task CounterKeepsItsObjectAndDrainFollowsTheAttackersDefender(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var secondDefender = game.Players[^1];
        var first = Bear(game, you);
        var second = Bear(game, you);
        game.Place(you, "Campaign of Vengeance");
        game.Place(you, "Gleam of Battle");
        game.Place(game.Bob, "Righteous Cause");
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();

        await DefendingPlayerDamageInAGameTests.Declare(game, you, (first, game.Bob), (second, secondDefender));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        if (seats == 4)
            Assert.True(game.Game.Combat!.Reselect(first.Ref, AttackTarget.Player(secondDefender)));
        game.Leave(second, ZoneType.Exile);
        game.Place(you, second);
        await game.ResolveAsync();

        Assert.Equal(1, first.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, second.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(life[0] + 2, you.LifeTotal);
        // CR 508.5: the first creature attacks the other player now; the second attacked them as it left combat.
        Assert.Equal(life[1] + (seats == 4 ? 2 : 0), game.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(life[^1] - 2, secondDefender.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Circle of Flame", 1)]
    [Validates("Raking Canopy", 1)]
    [Validates("Riddlekeeper", 1)]
    public async Task FlyingAndGroundAttackersTriggerDifferentWatchers(int seats)
    {
        using var game = Seats(seats);
        var actor = game.Bob;
        var you = game.Alice;
        var ground = Bear(game, actor);
        var air = (Permanent)game.Place(actor, "Storm Crow");
        var walker = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 4).Build(), you));
        var circle = game.Place(you, "Circle of Flame");
        var canopy = game.Place(you, "Raking Canopy");
        game.Place(you, "Riddlekeeper");
        game.SetTurn(actor, StepStateType.DeclareAttackers);
        var hits = game.Record<DamageDealtEvent>();
        var library = actor.Zones.Library.Count;

        await DefendingPlayerDamageInAGameTests.Declare(game, actor, (ground, walker), (air, you));
        await DefendingPlayerDamageInAGameTests.Announce(game, actor);
        await game.ResolveAsync();

        Assert.Equal(library - 4, actor.Zones.Library.Count);
        Assert.Equal(ground, Assert.Single(hits, hit => hit.SourceCard == circle && hit.Amount == 1).TargetCard);
        Assert.Equal(air, Assert.Single(hits, hit => hit.SourceCard == canopy && hit.Amount == 4).TargetCard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Cavalcade of Calamity", 1)]
    public async Task SmallAttackerDealsDamageThroughItsWatcherToTheAttackedPlaneswalker(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var walker = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 4).Build(), game.Bob));
        var small = (Permanent)game.Place(you, "Storm Crow");
        var large = Bear(game, you);
        var source = game.Place(you, "Cavalcade of Calamity");
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var hits = game.Record<DamageDealtEvent>();

        await DefendingPlayerDamageInAGameTests.Declare(game, you, (small, walker), (large, game.Bob));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        await game.ResolveAsync();

        Assert.Equal(walker, Assert.Single(hits, hit => hit.SourceCard == source && hit.Amount == 1).TargetCard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Hellrider", 2)]
    public async Task HellriderHitsThePlayersAndPlaneswalkersItsControllersCreaturesAttack(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var source = (Permanent)game.Place(you, "Hellrider");
        Assert.Equal("{2}{R}{R}", source.ManaCost);
        Assert.True(source.HasType(CardType.Creature));
        Assert.True(source.HasSubtype(CardSubtype.Devil));
        Assert.Equal(3, source.GetEffectivePower());
        Assert.Equal(3, source.GetEffectiveToughness());
        Assert.Same(you, source.Owner);
        Assert.Same(you, source.Controller);
        Assert.True(CombatAbilities.HasHaste(source));

        Permanent Walker(string name) => (Permanent)game.Place(foe,
            DefinitionBuild.Build(CardDefinition.Planeswalker(name, "{3}", 4).Build(), foe));
        var walker = Walker("Fixture Walker");
        var departed = Walker("Fixture Departed Walker");
        var battle = await AttackedRecipientInAGameTests.Battle(game, foe);
        var attacker = Bear(game, you);
        var third = Bear(game, you);
        var fourth = Bear(game, you);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var hits = game.Record<DamageDealtEvent>();
        await DefendingPlayerDamageInAGameTests.Declare(game, you,
            (source, foe), (attacker, walker), (third, departed), (fourth, battle));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        game.Leave(departed, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(19, foe.LifeTotal);
        Assert.Equal(walker, Assert.Single(hits, hit => hit.SourceCard == source && hit.TargetCard is not null).TargetCard);
        Assert.Equal(2, hits.Count(hit => hit.SourceCard == source && hit.Amount == 1));

        game.SetTurn(foe, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, foe, (Bear(game, foe), you));
        await DefendingPlayerDamageInAGameTests.Announce(game, foe);
        await game.ResolveAsync();
        Assert.Equal(2, hits.Count(hit => hit.SourceCard == source));
    }

    [Theory]
    [InlineData(2, false, "Blood Reckoning")]
    [InlineData(2, true, "Blood Reckoning")]
    [InlineData(4, false, "Blood Reckoning")]
    [InlineData(4, true, "Blood Reckoning")]
    [InlineData(2, false, "Revenge of Ravens")]
    [InlineData(2, true, "Revenge of Ravens")]
    [InlineData(4, false, "Revenge of Ravens")]
    [InlineData(4, true, "Revenge of Ravens")]
    public async Task BothBotsLeaveTheLethalAttackersAtHome(int seats, bool client, string watcher)
    {
        using var game = Seats(seats, life: 3);
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, watcher);
        for (var index = 0; index < 4; index++) Bear(game, game.Alice);
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1123))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.InRange(declared.Count, 1, 2);
        Assert.Equal(3 - declared.Count, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsAttackWithTheirSafeCreatures(int seats, bool client, bool caltrops)
    {
        using var game = Seats(seats);
        if (caltrops) game.Place(game.Bob, "Caltrops");
        var bear = Bear(game, game.Alice);
        var hawk = (Permanent)game.Place(game.Alice, "Suntail Hawk");
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1123))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Contains(declared, attack => attack.Attacker == bear);
        Assert.Equal(!caltrops, declared.Any(attack => attack.Attacker == hawk));
    }

    [Fact]
    public async Task TheHeuristicBotDeclaresAGoadedCreatureDespiteCaltrops()
    {
        using var game = Seats(4);
        game.Place(game.Bob, "Caltrops");
        var hawk = (Permanent)game.Place(game.Alice, "Suntail Hawk");
        hawk.ClearSummoningSickness();
        Assert.True(game.Game.Goad(game.Bob, hawk));
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        // CR 508.1c–d: goad requires the attack, and requires another defender when possible.
        var attack = Assert.Single(declared, attack => attack.Attacker == hawk);
        Assert.NotSame(game.Bob, attack.DefendingPlayer);
        Assert.Equal(ZoneType.Graveyard, hawk.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsOnlyGiveIsperiaACardWhenTheAttackPays(bool client, bool lethal)
    {
        using var game = Seats(2);
        if (lethal)
        {
            using var scope = game.Game.EnterScope();
            game.Bob.LoseLife(19);
        }
        game.Script(game.Bob).QueueYesNo(true);
        var watcher = (Permanent)game.Place(game.Bob, "Isperia, Supreme Judge");
        watcher.Tap();
        var hawk = (Permanent)game.Place(game.Alice, "Suntail Hawk");
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1123))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(lethal, declared.Any(attack => attack.Attacker == hawk));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCountTheMinotaursPowerFromItsOwnAttack(int seats, bool client)
    {
        using var game = Seats(seats);
        using (game.Game.EnterScope())
            foreach (var foe in game.Players.Skip(1)) foe.LoseLife(16);
        var warcaller = (Permanent)game.Place(game.Alice, "Kragma Warcaller");
        var minotaur = (Permanent)game.Place(game.Alice, "Hurloon Minotaur");
        var bear = Bear(game, game.Alice);
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1123))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        warcaller.Tap();
        var forecast = Assert.IsType<AttackerPumpForecast>(AttackerPumpForecast.For(game.Alice));
        Assert.Equal(4, forecast.UnblockedDamage([minotaur]));
        Assert.Equal(2, forecast.UnblockedDamage([bear]));
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Contains(hits, hit => hit.SourceCard == minotaur && hit.Amount == 4);
    }

    [Theory]
    [InlineData("Search the Premises", false, "Suntail Hawk", -1)]
    [InlineData("Riddlekeeper", false, "Suntail Hawk", -1)]
    [InlineData("Windreader Sphinx", true, "Suntail Hawk", 1)]
    [InlineData("Ognis, the Dragon's Lash", true, "Raging Goblin", 1)]
    [InlineData("Zoraline, Cosmos Caller", true, "Zoraline, Cosmos Caller", 1)]
    public void TheForecastValuesTheInstructionForTheSeatItAffects(
        string watcher, bool underOurControl, string attackingCreature, int expectedSign)
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(underOurControl ? game.Alice : game.Bob, watcher);
        var attacker = watcher == attackingCreature ? source : (Permanent)game.Place(game.Alice, attackingCreature);
        using var scope = game.Game.EnterScope();
        var forecast = Assert.IsType<WatchedCombatForecast>(AttackRewardPolicy.WatchDeclaration(game.Alice));

        Assert.Equal(expectedSign, Math.Sign(forecast.ForAttack(attacker, game.Bob).InstructionValue));
        Assert.Equal(underOurControl ? expectedSign : 0, Math.Sign(forecast.ForAttack(attacker, game.Carol).InstructionValue));
    }

    [Fact]
    public void PreviewingAnAttackDoesNotAdvanceTheGameClock()
    {
        using var game = Seats(4);
        game.Place(game.Bob, "Caltrops");
        var hawk = (Permanent)game.Place(game.Alice, "Suntail Hawk");
        using var scope = game.Game.EnterScope();
        var clock = Assert.IsType<LogicalClock>(game.Game.Clock);
        var before = clock.Now;

        var result = Assert.IsType<WatchedCombatForecast>(AttackRewardPolicy.WatchDeclaration(game.Alice))
            .ForAttack(hawk, game.Carol);

        Assert.True(result.Removes(hawk));
        Assert.Equal(before, clock.Now);
    }

    private static Permanent Bear(TestGame game, Majik.Core.Players.Player owner) =>
        (Permanent)game.Place(owner, "Grizzly Bears");

    private static TestGame Seats(int seats, int life = 20)
    {
        TestSeat Seat(int starting = 20) => new(Life: starting, Deck: [.. Enumerable.Repeat("Plains", 12)]);
        return seats == 2 ? new TestGame(Seat(life), Seat(), seed: 1123)
            : new TestGame(Seat(life), Seat(), Seat(), seed: 1123, dave: Seat(), playersGame: true);
    }
}
