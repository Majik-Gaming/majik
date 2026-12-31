using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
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

    // CR 108.3, 404.2: the graveyard is the owner's, whoever controlled the permanent.
    [Fact]
    public async Task ADeathNamesTheOwnersGraveyardOrTheLastController()
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new());
        game.Place(game.Alice, "Liability");
        game.Place(game.Alice, "Dingus Staff");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Carol!));
        game.Leave(bear, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal([20, 19, 18, 20], game.Players.Select(player => player.LifeTotal));
    }

    // CR 603.10a: flying is asked of the creature as it was, not of the card in the graveyard.
    [Fact]
    public async Task ADeathLooksBackAtFlyingGivenOrTakenByAnAura()
    {
        foreach (var (name, aura, counters) in new[] { ("Grizzly Bears", "Flight", 1), ("Serra Angel", "Grounded", 0) })
        {
            using var game = new TestGame(bob: new());
            var soulcatcher = (Permanent)game.Place(game.Alice, "Soulcatcher");
            var creature = (Permanent)game.Place(game.Bob, name);
            var attached = (Permanent)game.Place(game.Bob, aura);
            using (game.Game.EnterScope()) attached.AttachTo(creature);
            game.Leave(creature, ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Equal(counters, soulcatcher.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
        }
    }

    // CR 603.2: "only once each turn" is counted for each object by itself.
    [Fact]
    public async Task EachCopyCountsItsOwnOnceEachTurn()
    {
        using var game = new TestGame(bob: new());
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var first = (Permanent)game.Place(game.Alice, "Morbid Opportunist");
        await Dies(1);
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(first, game.Alice, 1, game.Services.Zones);
        await Dies(2);
        await Dies(2);

        async Task Dies(int drawn)
        {
            game.Leave((Permanent)game.Place(game.Bob, "Grizzly Bears"), ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Equal(drawn, game.Alice.Zones.Hand.Count);
        }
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
            var scout = AddBody(game, game.Alice, 0, 1, token: true);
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
    public async Task BothBotsKeepAnEvenChumpAndAvoidTwoLethalChumps(int seats, bool desktop)
    {
        foreach (var batch in new[] { false, true })
        {
            using var game = BotTable(seats);
            game.Alice.LifeTotal = batch ? 3 : 20;
            for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
            game.Place(game.Bob, "Fecundity");
            Permanent[] attackers = batch
                ? [AddBody(game, game.Bob, 1, 4), AddBody(game, game.Bob, 1, 4)]
                : [(Permanent)game.Place(game.Bob, "Hill Giant")];
            Permanent[] blockers = batch
                ? [AddBody(game, game.Alice, 0, 1, token: true), AddBody(game, game.Alice, 0, 1, token: true)]
                : [(Permanent)game.Place(game.Alice, "Grizzly Bears")];
            if (batch)
            {
                game.Place(game.Bob, "Dingus Staff");
                game.Place(game.Bob, "Fecundity");
                game.Place(game.Bob, "Fecundity");
            }
            game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
            LiveAttack.Declare(game.Bob, game.Alice, attackers);
            Assert.Empty((await Bot(game, desktop).DeclareBlockersAsync(game.Context(game.Alice), attackers, blockers)).Blockers);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCountADeathAndAnUnblockedHitTogether(int seats, bool desktop)
    {
        using var game = BotTable(seats);
        game.Alice.LifeTotal = 4;
        var large = (Permanent)game.Place(game.Bob, "Hill Giant");
        var small = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var blocker = AddBody(game, game.Alice, 3, 3, token: true);
        game.Place(game.Bob, "Dingus Staff");
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, large, small);
        var block = Assert.Single((await Bot(game, desktop).DeclareBlockersAsync(game.Context(game.Alice),
            [large, small], [blocker])).Blockers);
        Assert.Same(small, block.Attacker);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCountOneOrMoreDeathsOncePerCombatDamageStep(int seats, bool desktop)
    {
        using var game = BotTable(seats);
        game.Alice.LifeTotal = 3;
        var watcher = CardDefinition.Enchantment("Fixture Death Watcher", "").WithAbility(new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies,
                OneOrMore: true),
            new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2)))).Build();
        game.Place(game.Alice, DefinitionBuild.Build(watcher, game.Alice));
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Fecundity");
        Permanent[] attackers = [AddBody(game, game.Bob, 1, 4), AddBody(game, game.Bob, 1, 4)];
        Permanent[] blockers = [AddBody(game, game.Alice, 0, 1, token: true), AddBody(game, game.Alice, 0, 1, token: true)];
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attackers);

        var plan = await Bot(game, desktop).DeclareBlockersAsync(game.Context(game.Alice), attackers, blockers);
        Assert.Equal(2, plan.Blockers.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsDistinguishRequiredAndOptionalDrawFromAShortLibrary(int seats, bool desktop)
    {
        using var game = BotTable(seats);
        var bigger = game.Place(game.Bob, "Craw Wurm");
        var enchanted = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Fecundity");
        var destroy = new TargetRequest("target creature", 1, 1, [bigger, enchanted])
            { Effect = new EffectDef.Destroy(new Affected.Target(0)), Intent = BotIntent.Removal };
        Assert.Same(bigger, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));
        game.Place(game.Bob, "Forest", ZoneType.Library);
        var aura = (Permanent)game.Place(game.Bob, "Bequeathal");
        using (game.Game.EnterScope()) aura.AttachTo(enchanted);
        Assert.Same(enchanted, Assert.Single(await Bot(game, desktop).ChooseTargetsAsync(game.Context(game.Alice), destroy)));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    public async Task BothBotsRefuseLethalSacrificePricesAndCanSelectSafeFodder(int seats, bool desktop, bool spell)
    {
        foreach (var (safe, staff) in new[] { (false, true), (false, false), (true, true), (true, false) })
        {
            using var game = BotTable(seats);
            game.Alice.LifeTotal = staff ? 2 : 1;
            game.Place(game.Bob, staff ? "Dingus Staff" : "Liability");
            var paper = AddBody(game, game.Alice, 0, 1);
            var fodder = safe ? AddBody(game, game.Alice, 1, 1, token: !staff) : null;
            if (safe && staff)
                game.Services.Replacements.Register(new Majik.Core.Keywords.UnearthExileReplacement(fodder!));
            game.Place(game.Bob, "Craw Wurm");
            for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
            var offered = game.Place(game.Alice, spell ? "Village Rites" : "Attrition",
                spell ? ZoneType.Hand : ZoneType.Battlefield);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, "B");
            var bot = Bot(game, desktop);
            var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
            if (!safe)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                continue;
            }
            if (spell) Assert.Same(offered, Assert.IsType<PriorityAction.CastSpell>(action).Card);
            else Assert.Same(offered, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
            game.SetAgent(game.Alice, bot);
            Assert.True(await game.ActAsync(game.Alice, action));
            Assert.False(fodder!.IsPresentOnBattlefield);
            if (staff) Assert.Equal(ZoneType.Exile, fodder.Zone);
            Assert.True(paper.IsPresentOnBattlefield);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsDeclineToSacrificeADoomedCreatureIntoALethalTrigger(int seats, bool desktop)
    {
        using var game = BotTable(seats);
        game.Alice.LifeTotal = 2;
        var doomed = game.Place(game.Alice, "Grizzly Bears");
        var destroy = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.Place(game.Bob, "Dingus Staff");
        game.Place(game.Alice, "Village Rites", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "BBB");
        game.AddMana(game.Alice, "B");
        Assert.True(await game.CastAsync(game.Bob, destroy, doomed));
        Assert.True(SacrificeSituation.IsDoomed((Permanent)doomed));

        Assert.IsType<PriorityAction.PassAction>(await Bot(game, desktop).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    private static TestGame BotTable(int seats) => new(bob: new(), carol: seats == 4 ? new() : null,
        dave: seats == 4 ? new() : null, seed: 83);

    private static Permanent AddBody(TestGame game, Majik.Core.Players.Player owner, int power, int toughness, bool token = false)
    {
        var body = (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Scout", "", power, toughness).Build(), owner);
        body.IsToken = token;
        return (Permanent)game.Place(owner, body);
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

    // CR 509.1a: an attack on a planeswalker takes no life, so no creature is thrown away to save any.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheDesktopBotChumpsOnlyForItsOwnLife(int seats, bool atPlayer)
    {
        using var game = BotTable(seats);
        game.Alice.LifeTotal = 5;
        var walker = game.Place(game.Alice, "Jace Beleren");
        var attacker = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var scout = AddBody(game, game.Alice, 1, 1);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, atPlayer ? game.Alice : walker, attacker);
        var plan = await Bot(game, desktop: true).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [scout]);
        Assert.Equal(atPlayer ? 1 : 0, plan.Blockers.Count);
    }

    // At 5 life under Dingus Staff the 1/3 has to stop a 2/1 and the 0/2 has to chump the 3/4. Every other plan loses, and
    // no single change to the first proposal reaches this one.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsFindTheAssignmentThatSurvives(int seats, bool desktop)
    {
        using var game = BotTable(seats);
        game.Alice.LifeTotal = 5;
        game.Place(game.Bob, "Dingus Staff");
        Permanent[] attackers = [AddBody(game, game.Bob, 2, 1), AddBody(game, game.Bob, 3, 4), AddBody(game, game.Bob, 2, 1)];
        Permanent[] blockers = [AddBody(game, game.Alice, 1, 3), AddBody(game, game.Alice, 0, 2)];
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attackers);
        var plan = await Bot(game, desktop).DeclareBlockersAsync(game.Context(game.Alice), attackers, blockers);
        Assert.Equal(2, plan.Blockers.Count);
        Assert.Same(attackers[1], plan.Blockers.Single(block => block.Blocker == blockers[1]).Attacker);
        Assert.NotSame(attackers[1], plan.Blockers.Single(block => block.Blocker == blockers[0]).Attacker);
    }

    // CR 704.5b
    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(false, 1, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, 2, true)]
    public async Task BothBotsTurnDownADrawFromAnEmptyLibrary(bool desktop, int library, bool draws)
    {
        using var game = BotTable(2);
        for (var i = 0; i < library; i++) game.Place(game.Alice, "Craw Wurm", ZoneType.Library);
        game.Place(game.Bob, "Fecundity");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetAgent(game.Alice, Bot(game, desktop));
        game.Leave(bear, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.False(game.Alice.HasLost);
        Assert.Equal(draws ? 1 : 0, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepHomeAttackersWhoseDeathsWouldLose(int seats, bool desktop)
    {
        foreach (var (life, watched, most) in new[] { (2, false, 2), (2, true, 0), (4, true, 1), (20, true, 2) })
        {
            using var game = BotTable(seats);
            game.Alice.LifeTotal = life;
            if (watched) game.Place(game.Bob, "Dingus Staff");
            Permanent[] attackers = [AddBody(game, game.Alice, 3, 3), AddBody(game, game.Alice, 3, 3)];
            foreach (var rival in game.Players.Skip(1))
                for (var i = 0; i < 2; i++) AddBody(game, rival, 3, 3);
            game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
            var plan = await Bot(game, desktop).DeclareAttackersAsync(game.Context(game.Alice), attackers);
            Assert.InRange(plan.Attackers.Count, 0, most);
        }

        // The last opponent is dead before the trigger could resolve.
        using var won = BotTable(2);
        won.Alice.LifeTotal = 2;
        won.Bob.LifeTotal = 3;
        won.Place(won.Bob, "Dingus Staff");
        Permanent[] all = [AddBody(won, won.Alice, 3, 3), AddBody(won, won.Alice, 3, 3)];
        AddBody(won, won.Bob, 3, 3);
        won.SetTurn(won.Alice, StepStateType.DeclareAttackers);
        Assert.Equal(2, (await Bot(won, desktop).DeclareAttackersAsync(won.Context(won.Alice), all)).Attackers.Count);
    }

    private static IPlayerAgent Bot(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 83, Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static CardEntity CatalogueLine() => EmbeddedCardRepository.Shared.GetByName("Magnetic Mine")!;
}
