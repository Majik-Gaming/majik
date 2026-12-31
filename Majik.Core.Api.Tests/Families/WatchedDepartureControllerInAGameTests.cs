using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class WatchedDepartureControllerInAGameTests
{
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 2, true)]
    public async Task MagneticMineDamagesTheLastControllerOfEachOtherArtifact(int seats, int artifacts, bool exile)
    {
        using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var mine = CatalogueLine();
        var definition = CardDefinition.Artifact(mine.Name, mine.ManaCost!);
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(mine.OracleText!, mine, out _);
        Assert.NotNull(frame);
        var source = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition.WithAbility(frame).Build(), game.Bob));
        var stolen = Enumerable.Range(0, artifacts).Select(_ => (Permanent)game.Place(game.Alice, "Sol Ring")).ToArray();
        var controller = game.Players.Last();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        if (exile) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        using (game.Game.EnterScope())
        {
            foreach (var artifact in stolen)
                game.Services.Effects.Register(ControlEffects.Gain(artifact, controller));
            game.Services.Zones.MoveCardsTo([.. stolen.Append(source).Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
        }

        await game.ResolveAsync();

        foreach (var player in game.Players)
            Assert.Equal(life[player] - (player == controller && !exile ? 2 * artifacts : 0), player.LifeTotal);
    }

    [Theory]
    [InlineData("Kaya's Ghostform", ZoneType.Exile, false, false, true)]
    [InlineData("Kaya's Ghostform", ZoneType.Graveyard, false, true, false)]
    [InlineData("Kaya's Ghostform", ZoneType.Exile, true, false, false)]
    [InlineData("Kaya's Ghostform", ZoneType.Hand, false, false, false)]
    [InlineData("False Demise", ZoneType.Graveyard, false, false, true)]
    [InlineData("Fungal Fortitude", ZoneType.Graveyard, false, false, true)]
    public async Task OnlyTheFirstArrivalOfTheHostCanReturn(string name, ZoneType destination, bool token, bool leavesAgain, bool returns)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new());
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = row.OracleText!.Split('\n').Last();
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, row, out _);
        Assert.NotNull(frame);
        var template = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Permanent victim = template;
        if (token)
        {
            using var scope = game.Game.EnterScope();
            victim = TokenFactory.CreateCopies(template, game.Bob, 1, game.Services.Zones).Single();
        }
        var untouched = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var oldRef = victim.Ref;
        var definition = CardDefinition.Artifact(name, "").WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        using (game.Game.EnterScope())
        {
            source.AttachTo(victim);
            if (name == "Kaya's Ghostform")
                game.Services.Effects.Register(ControlEffects.Gain(victim, game.Alice));
            game.Services.Zones.MoveCardsTo([new ZoneMove(victim, destination), new ZoneMove(source, ZoneType.Graveyard)]);
        }

        if (leavesAgain)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(victim, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Graveyard);
        }

        await game.ResolveAsync();

        var returned = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>())
            .SingleOrDefault(card => card.InstanceId == oldRef.CardId);
        if (returns)
        {
            Assert.NotNull(returned);
            Assert.NotEqual(oldRef, returned.Ref);
            Assert.Same(name == "Fungal Fortitude" ? game.Bob : game.Alice, returned.Controller);
            Assert.Equal(name == "Fungal Fortitude", returned.IsTapped);
        }
        else Assert.Null(returned);
        Assert.Equal(ZoneType.Graveyard, untouched.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStolenCreaturesLastControllerChoosesWhetherToDraw(bool accepts)
    {
        using var game = new TestGame(bob: new(), carol: new());
        var row = EmbeddedCardRepository.Shared.GetByName("Fecundity")!;
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(row.OracleText!, row, out _);
        Assert.NotNull(frame);
        var definition = CardDefinition.Enchantment(row.Name, row.ManaCost!).WithAbility(frame);
        game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        foreach (var player in game.Players) game.Place(player, "Forest", ZoneType.Library);
        var answers = new List<(Majik.Core.Players.Player, bool)>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry is { Decision: Majik.Core.Decisions.YesNo question, Answer: bool yes })
                answers.Add((question.For, yes));
        };
        game.Script(game.Carol!).QueueYesNo(accepts);
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.Gain(bear, game.Carol!));
            game.Services.Zones.MoveCardsTo([new ZoneMove(bear, ZoneType.Graveyard)]);
        }
        await game.ResolveAsync();

        Assert.Equal((game.Carol, accepts), Assert.Single(answers));
        Assert.Equal(accepts ? 1 : 0, game.Carol!.Zones.Hand.CardsView.Count);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    // CR 903.9a: the commander dies, then its owner may move the graveyard object before False Demise resolves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderCanLeaveTheGraveyardBeforeTheReturn(bool toCommand)
    {
        using var game = new TestGame(alice: new(Commanders: ["Sram, Senior Edificer"]),
            bob: new(Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        var commander = (Permanent)game.CommandersOf(game.Bob)[0];
        game.Place(game.Bob, commander);
        var aura = (Permanent)game.Place(game.Alice, "False Demise");
        aura.AttachTo(commander);
        game.Script(game.Bob).QueueYesNo(toCommand);
        game.Leave(commander, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(toCommand ? ZoneType.Command : ZoneType.Battlefield, commander.Zone);
        if (!toCommand) Assert.Same(game.Alice, commander.Controller);
    }

    [Theory]
    [InlineData(2, false, "False Demise")]
    [InlineData(2, true, "False Demise")]
    [InlineData(4, false, "False Demise")]
    [InlineData(4, true, "False Demise")]
    [InlineData(4, false, "Fungal Fortitude")]
    [InlineData(4, true, "Fungal Fortitude")]
    public async Task BothBotsEnchantTheCreatureWhoseReturnHelpsThem(int seats, bool desktop, string name)
    {
        using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null,
            dave: seats == 4 ? new() : null, seed: 83);
        var enemy = (Permanent)game.Place(game.Players[^1], "Serra Angel");
        if (seats == 4) game.Place(game.Carol!, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var built = DefinitionGenerator.Generate(row).Card!.Definition;
        var aura = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(built, game.Alice), ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2UB");
        game.SetAgent(game.Alice, desktop ? new BotPlayerAgent(game.Alice, new BotConfig("Default",
            RandomSeed: 83, Strategy: "heuristic")) : new HeuristicBotAgent());
        await game.ResolveAsync();
        Assert.Same(name == "False Demise" ? enemy : ally, aura.AttachedTo);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsWeighLethalAndProfitableChumpBlocks(int seats, bool desktop)
    {
        foreach (var (watcher, life, block) in new (string? Card, int Life, bool Block)[]
            { (null, 2, true), ("Dingus Staff", 2, false), (null, 20, false), ("Fecundity", 20, true) })
        {
            using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null,
                dave: seats == 4 ? new() : null, seed: 83);
            game.Alice.LifeTotal = life;
            game.Place(game.Alice, "Forest", ZoneType.Library);
            if (watcher is not null) game.Place(game.Bob, watcher);
            var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
            var scout = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
                CardDefinition.Creature("Fixture Scout", "{1}", 1, 1).Build(), game.Alice));
            game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
            LiveAttack.Declare(game.Bob, game.Alice, attacker);
            var plan = await Bot(game, desktop).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [scout]);
            Assert.Equal(block ? 1 : 0, plan.Blockers.Count);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsLeaveAFetchLandAloneWhenItsDeathWouldBeLethal(int seats, bool desktop)
    {
        foreach (var egg in new[] { false, true })
        {
            using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null,
                dave: seats == 4 ? new() : null, seed: 83);
            game.Alice.LifeTotal = 2;
            var fetch = game.Place(game.Alice, "Terramorphic Expanse");
            for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
            if (egg) game.Place(game.Bob, "Dingus Egg");
            game.SetTurn(game.Alice);
            var action = await Bot(game, desktop).ChoosePriorityActionAsync(game.Context(game.Alice));
            if (egg) Assert.IsType<PriorityAction.PassAction>(action);
            else Assert.Same(fetch, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeALethalDepartureOverABiggerCreature(bool desktop)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new(), seed: 83);
        var larger = game.Place(game.Bob, "Craw Wurm");
        var lethal = game.Place(game.Carol, "Grizzly Bears");
        var destroy = new TargetRequest("target creature", 1, 1, [larger, lethal])
            { Effect = new EffectDef.Destroy(new Affected.Target(0)), Intent = BotIntent.Removal };
        Assert.Same(larger, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));
        game.Carol.LifeTotal = 2;
        game.Place(game.Players[3], "Dingus Staff");
        Assert.Same(lethal, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAvoidGivingMorbidOpportunistADrawUntilItsTriggerIsSpent(bool desktop)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new(), seed: 83);
        var rival = CardDefinition.Creature("Fixture Rival", "{2}{B}", 1, 3)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EachUpkeep(),
                new EffectDef.Draw(new QuantityDef.Fixed(1)))).Build();
        var other = game.Place(game.Bob, DefinitionBuild.Build(rival, game.Bob));
        var morbid = game.Place(game.Bob, "Morbid Opportunist");
        var departed = game.Place(game.Carol, "Grizzly Bears");
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        var destroy = new TargetRequest("target creature", 1, 1, [other, morbid])
            { Effect = new EffectDef.Destroy(new Affected.Target(0)), Intent = BotIntent.Removal };
        Assert.Same(morbid, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardsTo([new ZoneMove(departed, ZoneType.Graveyard)]);
        await game.ResolveAsync();
        Assert.Equal(1, game.Bob.Zones.Hand.Count);
        Assert.Same(other, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));
    }

    private static IPlayerAgent Bot(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 83, Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static CardEntity CatalogueLine() => EmbeddedCardRepository.Shared.GetByName("Magnetic Mine")!;
}
