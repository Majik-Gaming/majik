using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("seeded four-seat games play each bot's decisions through a turn")]
public sealed class JoinedStackInstructionsInAGameTests
{
    [Theory]
    [InlineData("{T}: Draw two cards, then discard three cards. Seek a card.")]
    [InlineData("{T}: Draw two cards. If you do, discard three cards.")]
    [InlineData("{T}: Target player loses 1 life and target player draws a card.")]
    [InlineData("Sacrifice this creature: Draw a card and put a +1/+1 counter on this creature.")]
    [InlineData("{T}: Draw a card. You gain 1 life. Draw a card. You gain 1 life.")]
    public void AJoinedLineRefusesUnsupportedRidersTargetsOrSourceChanges(string words)
    {
        const string known = "{T}: Draw two cards, then discard three cards.";
        var family = new JoinedActivationFamily();
        Assert.NotNull(family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = known }, known));
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = words };
        Assert.Null(family.Read(card, words));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BloodArtistSeesBothDeathsAndSkipsAnIllegalTarget(int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Blood Artist")!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Number > 0);
        var reading = DefinitionGenerator.ReadPermanentLine(row, line);
        Assert.NotNull(reading);
        var ability = Assert.IsType<TriggeredAbilityDef>(Assert.Single(reading.Abilities));
        var definition = CardDefinition.Creature(row.Name, "{1}{B}", 0, 1).WithAbility(ability).Build();
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [row.Name] = definition });
        var artist = game.Place(game.Alice, row.Name);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var sweeper = game.Place(game.Alice, "Day of Judgment", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2WW");
        var legal = game.Bob;
        var leaves = game.Players.Last();
        game.Script(game.Alice).QueueTargets([legal]);
        game.Script(game.Alice).QueueTargets([leaves]);
        var life = game.Record<LifeChangedEvent>();

        Assert.True(await game.CastAsync(game.Alice, sweeper));
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
                if (seats == 4) game.Game.Leave(leaves, LeaveReason.Conceded);
                return PriorityAction.Pass;
            });
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, artist.Zone);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(seats == 4 ? 19 : 18, legal.LifeTotal);
        Assert.Equal(seats == 4 ? 21 : 22, game.Alice.LifeTotal);
        Assert.Equal(seats == 4 ? new[] { legal, game.Alice } : [legal, game.Alice, legal, game.Alice],
            life.Select(change => change.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSacrificedArtifactGainsLifeBeforeDrawing(int seats)
    {
        const string name = "Candy Trail";
        using var four = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = CardDefinition.Artifact(name, "{1}").WithAbility(ActivationOf(name)).Build(),
        });
        var source = (Permanent)game.Place(game.Alice, name);
        var pridemate = game.Place(game.Alice, "Ajani's Pridemate");
        var drawn = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2");
        var events = new List<string>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            Assert.Same(game.Alice, change.Player);
            Assert.Equal(3, change.NewLife - change.PreviousLife);
            events.Add("gain");
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => events.Add("draw"));
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added =>
        {
            if (added.Target == pridemate) events.Add("trigger");
        });
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Empty(events);
        await game.ResolveAsync();
        Assert.Equal(["gain", "draw", "trigger"], events);
        Assert.Same(drawn, Assert.Single(game.Alice.Zones.Hand.GetCards()));
    }

    [Theory]
    [InlineData("Bazaar of Baghdad", 2, false)]
    [InlineData("Bazaar of Baghdad", 4, false)]
    [InlineData("Collector's Vault", 2, false)]
    [InlineData("Collector's Vault", 4, false)]
    [InlineData("Collector's Vault", 4, true)]
    public async Task DiscardUsesTheHandAfterDrawing(string name, int seats, bool emptyLibrary)
    {
        using var four = TestGame.AtLeastSeats(seats);
        var vault = name == "Collector's Vault";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = (vault ? CardDefinition.Artifact(name, "{2}") : CardDefinition.Land(name))
                .WithAbility(ActivationOf(name)).Build(),
        });
        var source = (Permanent)game.Place(game.Alice, name);
        var original = vault ? game.Place(game.Alice, "Swamp", ZoneType.Hand) : null;
        var top = emptyLibrary ? null : game.Place(game.Alice, "Forest", ZoneType.Library);
        var other = vault ? null : game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetTurn(game.Alice, turn: 2);
        if (vault) game.AddMana(game.Alice, "2");
        if (vault) game.Script(game.Alice).QueueFromHand(top ?? original!);
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.True(source.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(emptyLibrary ? 0 : vault ? 1 : 2, draws.Count);
        Assert.Equal(!vault || emptyLibrary ? 0 : 1, game.Alice.Zones.Hand.Count);
        if (top is not null) Assert.Contains(discards, discard => discard.Card == top);
        if (other is not null) Assert.Contains(discards, discard => discard.Card == other);
        if (vault)
        {
            if (emptyLibrary) Assert.Same(original, Assert.Single(discards).Card);
            else Assert.Equal(ZoneType.Hand, original!.Zone);
            Assert.Single(moves, move => move.ToZone == ZoneType.Battlefield
                && move.Card is Permanent { IsToken: true, Name: "Treasure Token" });
        }
        Assert.Equal(emptyLibrary, game.Alice.HasLost);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task MidnightReaperDrawsEvenWhenTheDamageIsLethal(int seats, bool lethal)
    {
        const string name = "Midnight Reaper";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var ability = DefinitionGenerator.ReadPermanentLine(row,
            Assert.Single(PrintedLines.Of(row), line => line.Number > 0))?.Abilities;
        Assert.NotNull(ability);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = CardDefinition.Creature(name, "{2}{B}", 3, 2).WithAbility(Assert.Single(ability.Value)).Build(),
        });
        var reaper = game.Place(game.Alice, name);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Llanowar Elves");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var sweeper = game.Place(game.Alice, "Day of Judgment", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.Alice.LifeTotal = lethal ? 1 : 20;
        game.AddMana(game.Alice, "2WW");
        var damage = game.Record<Core.Domain.DomainEvents.DamageDealtEvent>();
        var lifeOnDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            Assert.Same(game.Alice, e.Player);
            Assert.True(game.Alice.IsInGame);
            lifeOnDraw.Add(game.Alice.LifeTotal);
        });
        Assert.True(await game.CastAsync(game.Alice, sweeper));
        await game.ResolveAsync();
        Assert.Equal(lethal ? [0] : new[] { 19, 18, 17 }, lifeOnDraw);
        Assert.Equal(lethal ? 1 : 3, damage.Count);
        Assert.All(damage, hit => Assert.Same(reaper, hit.SourceCard));
        Assert.Equal(lethal, game.Alice.HasLost);
    }

    [Fact]
    public async Task ACopyCarriesBothInstructionsAndKeepsTheSourceThatDied()
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 846);
        var reaper = game.Place(game.Alice, "Midnight Reaper");
        var departed = reaper.Ref;
        var aliceDraw = game.Place(game.Alice, "Forest", ZoneType.Library);
        var bobDraw = game.Place(game.Bob, "Island", ZoneType.Library);
        var stack = game.Services.Stack;
        game.Leave(reaper, ZoneType.Graveyard);
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            game.Services.Zones.MoveCard(reaper, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            var copy = Assert.IsType<TriggeredAbility>(OntoTheStack.TryCopyTrigger(stack, original, game.Bob, game.Services.EventBus));
            Assert.Equal(departed, copy.SourceObject);
            Assert.NotEqual(reaper.Ref, copy.SourceObject);
        }

        await game.ResolveAsync();

        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Hand, aliceDraw.Zone);
        Assert.Equal(ZoneType.Hand, bobDraw.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SlingGangCreatesGoblinsAndItsNewControllerCanSacrificeIt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var lieutenant = (Permanent)await game.EnterAsync(game.Alice, "Sling-Gang Lieutenant");
        await game.ResolveAsync();
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.All(tokens, token => Assert.Equal("Goblin Token", token.Name));

        using (game.Game.EnterScope()) lieutenant.ChangeController(game.Bob);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueChoice(_ => [lieutenant]);
        var ability = Assert.Single(lieutenant.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Bob, ability, game.Alice));
        Assert.Equal(ZoneType.Graveyard, lieutenant.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Single(game.Services.Stack.GetAll());
        await game.ResolveAsync();
        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(21, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FearOfLostTeethCanDamageACreatureAndStillGainLife(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Fear of Lost Teeth");
        var bear = (Creature)game.Place(game.Players[^1], "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(1, bear.Damage);
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task EachOpponentLosesLifeBeforeOneGainEvenWhenOneLossIsPrevented()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Vampire Neonate");
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2");
        game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
            (intent, _) => intent.Target == game.Carol, (_, _) => null));
        var life = game.Record<LifeChangedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(new[] { game.Bob, game.Players[^1], game.Alice }, life.Select(change => change.Player));
        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotAimsDeathCultistAtTheOpponentItCanDefeat(bool client)
    {
        const string name = "Death Cultist";
        using var game = new TestGame(carol: new(), dave: new(), seed: 643,
            definitions: new Dictionary<string, CardDefinition>
            {
                [name] = CardDefinition.Creature(name, "{B}", 1, 1).WithAbility(ActivationOf(name)).Build(),
            });
        var source = game.Place(game.Alice, name);
        game.Carol.LifeTotal = 1;
        game.SetTurn(game.Alice);
        var bot = Bot(game, client);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotKeepsItsHandAndAvoidsLethalLifeLoss(bool client)
    {
        const string bazaar = "Bazaar of Baghdad";
        const string replica = "Moriok Replica";
        using var game = new TestGame(carol: new(), dave: new(), seed: 448,
            definitions: new Dictionary<string, CardDefinition>
            {
                [bazaar] = CardDefinition.Land(bazaar).WithAbility(ActivationOf(bazaar)).Build(),
                [replica] = CardDefinition.Artifact(replica, "{3}").WithAbility(ActivationOf(replica)).Build(),
            });
        game.Place(game.Alice, bazaar);
        game.Place(game.Alice, replica);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        game.Alice.LifeTotal = 2;
        game.AddMana(game.Alice, "1B");
        Assert.IsType<PriorityAction.PassAction>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [InlineData("Death Cultist", false)]
    [InlineData("Death Cultist", true)]
    [InlineData("Vengeful Bloodwitch", false)]
    [InlineData("Vengeful Bloodwitch", true)]
    [InlineData("Bazaar of Baghdad", false)]
    [InlineData("Bazaar of Baghdad", true)]
    public async Task EitherBotCarriesItsDecisionIntoAFourSeatGame(string name, bool client)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 18)]);
        using var game = new TestGame(seat, seat, seat, seed: 448, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? BotSeat.Create(player, "Default", 448, "heuristic") : new HeuristicBotAgent());
        game.Place(game.Alice, name);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2");
        var threatened = game.Players[^1];
        threatened.LifeTotal = 1;
        var draws = game.Record<CardDrawnEvent>();
        if (name == "Vengeful Bloodwitch")
            game.Leave(game.Place(game.Alice, "Grizzly Bears"), ZoneType.Graveyard);

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.True(result.TurnsPlayed > 0);
        switch (name)
        {
            case "Death Cultist":
            case "Vengeful Bloodwitch":
                Assert.True(threatened.HasLost);
                Assert.Equal(21, game.Alice.LifeTotal);
                break;
            case "Bazaar of Baghdad":
                Assert.DoesNotContain(draws, draw => draw.Player == game.Alice);
                break;
        }
    }

    // A joined line with a step the projection does not value keeps the target choice it had (CR 601.2c, 603.3d).
    [Theory]
    [InlineData("Prayer of Binding", false)]
    [InlineData("Prayer of Binding", true)]
    [InlineData("Liminal Hold", false)]
    [InlineData("Liminal Hold", true)]
    public async Task EitherBotTakesAnOptionalTargetWhoseLineItDoesNotProject(string name, bool client)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 7);
        Bot(game, client);
        var angel = game.Place(game.Bob, "Serra Angel");
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, angel.Zone);
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    // One opponent of three falls. That is worth the only blocker unless another opponent then kills the bot.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EitherBotKeepsItsBlockersWhenAGroupDrainFinishesOnlyOneOpponent(bool client, bool threatened)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 5);
        var bot = Bot(game, client);
        var lampad = (Permanent)game.Place(game.Alice, "Lampad of Death's Vigil");
        game.Place(game.Alice, "Grizzly Bears");
        if (threatened)
            for (var i = 0; i < 2; i++) game.Place(game.Bob, "Colossal Dreadmaw");
        game.Alice.LifeTotal = 6;
        game.Carol.LifeTotal = 1;
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "1");
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (threatened) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(lampad, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
    }

    [Theory]
    [InlineData("Bazaar of Baghdad")]
    [InlineData("Blood Host")]
    [InlineData("Collector's Vault")]
    [InlineData("Intruding Soulrager")]
    [InlineData("Metalspinner's Puzzleknot")]
    public async Task AForkTakenOverAJoinedActivationEndsAsTheLiveGameDoes(string name)
    {
        using var game = new TestGame(seed: 93, carol: new(), dave: new());
        foreach (var player in game.Players) game.SetAgent(player, new ScriptedAgent { PlainAnswers = true });
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Bottomless Pool // Locker Room");
        game.Place(game.Alice, "Swamp", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, i % 2 == 0 ? "Forest" : "Island", ZoneType.Library);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2BB");
        var ability = source.Abilities.OfType<ActivatedAbility>()
            .Single(own => own.Definition is ActivatedAbilityDef { Effect: EffectDef.Instructions });
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        var stacked = Outcome(game.Players);

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(93),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(stacked, Outcome(game.Players));
        await game.ResolveAsync();

        Assert.NotEqual(stacked, Outcome(game.Players));
        Assert.Equal(Outcome(game.Players), Outcome(fork.State.Players));

        // Each game gives a token it makes its own identity.
        static string Outcome(IReadOnlyList<Majik.Core.Players.Player> players) => System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(players, stack: null, pendingTriggers: 0), "Token#[0-9a-f]+", "Token");
    }

    [Fact]
    public async Task AForkKeepsTheWholeJoinedActivationButDoesNotResolveTheLiveOne()
    {
        using var game = new TestGame(seed: 93, carol: new(), dave: new());
        var trail = (Permanent)game.Place(game.Alice, "Candy Trail");
        var draw = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, trail.Abilities.OfType<ActivatedAbility>().Single()));

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(93),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        var forkAlice = fork.State.Players[0];
        Assert.Equal(23, forkAlice.LifeTotal);
        Assert.Contains(forkAlice.Zones.Hand.GetCards(), card => card.InstanceId == draw.InstanceId);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Library, draw.Zone);
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Hand, draw.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void TheBotVisitsEachLegalTargetOnce(int count)
    {
        const string name = "Fixture";
        const string words = "{T}: Put a +1/+1 counter on target creature. You gain 1 life.";
        var card = new CardEntity { Name = name, TypeLine = "Artifact", OracleText = words };
        var family = new JoinedActivationFamily();
        var frame = family.From(family.Read(card, words)!)!;
        using var game = new TestGame();
        var definition = CardDefinition.Artifact(name, "{1}").WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Grizzly Bears");
        var visits = 0;
        var result = InstructionWorth.OfActivation(ability, game.Context(game.Alice), _ =>
        {
            visits++;
            return false;
        });
        Assert.Equal(count, visits);
        Assert.Equal(count > 0, result is { Aim: Permanent, Value: > 0 });
    }

    [Fact]
    public void TheJoinedJudgeAllocatesNothingForAnUnaffectedAbility()
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 709);
        var source = (Permanent)game.Place(game.Alice, "Prodigal Pyromancer");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var context = game.Context(game.Alice);
        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        Assert.Null(InstructionWorth.ActivationGain(ability, context));
        var before = Fingerprint();
        AllocationMeasurement.MeasureBytes(() => InstructionWorth.ActivationGain(ability, context)).AtMost(0);
        Assert.Equal(before, Fingerprint());
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static ActivatedAbilityDef ActivationOf(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Text.Contains(": ", StringComparison.Ordinal));
        var read = DefinitionGenerator.ReadPermanentLine(row, line);
        Assert.NotNull(read);
        return Assert.IsType<ActivatedAbilityDef>(Assert.Single(read.Abilities));
    }
}
