using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Bot decisions in multiplayer circles with mandatory targets, optional targets and optional resolution.")]
public sealed class BotChoiceCircleTests
{
    [Theory]
    [InlineData("Fiend Hunter", false)]
    [InlineData("Fiend Hunter", true)]
    [InlineData("Banisher Priest", false)]
    [InlineData("Banisher Priest", true)]
    public async Task ThreeSeatCircleEndsWhenThereIsAnotherTarget(string name, bool client)
    {
        using var game = new TestGame(carol: new());
        var holding = await StartThreeSeatCircle(game, name);
        var alternative = game.Place(game.Carol, "Kobolds of Kher Keep");
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.True(holding.Ref.Incarnation > 2);
        Assert.Equal(ZoneType.Exile, alternative.Zone);
    }

    [Theory]
    [InlineData("Banisher Priest", false, true)]
    [InlineData("Banisher Priest", true, true)]
    [InlineData("Fiend Hunter", false, false)]
    [InlineData("Fiend Hunter", true, false)]
    [InlineData("Werefox Bodyguard", false, false)]
    [InlineData("Werefox Bodyguard", true, false)]
    public async Task WithOneLegalTargetOnlyOptionalAbilitiesCanEndTheCircle(string name, bool client, bool mandatory)
    {
        using var game = new TestGame(carol: new(), dave: new());
        await StartThreeSeatCircle(game, name);
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Equal(mandatory ? 1 : 0, trips.Count);
        Assert.All(game.Players, seat => Assert.Equal(mandatory, seat.HasLost));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsLeaveACircleThatIncludesAHumanSeat(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var holding = await StartThreeSeatCircle(game, "Banisher Priest");
        var entering = Assert.IsAssignableFrom<Majik.Core.Spells.ISpell>(game.Services.Stack.Top).Card;
        game.Script(game.Carol).QueueTargets([entering]);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        game.SetAgent(game.Bob, Bot(game.Bob, client));
        game.SetAgent(game.Players[3], Bot(game.Players[3], client));
        var alternative = game.Place(game.Players[3], "Kobolds of Kher Keep");

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Empty(trips);
        var offered = Assert.Single(game.Script(game.Carol).TargetRequestsSeen);
        Assert.Contains(entering, offered.LegalCandidates);
        Assert.Contains(alternative, offered.LegalCandidates);
        Assert.True(holding.Ref.Incarnation > 2);
        Assert.Equal(ZoneType.Exile, alternative.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeparateSpellsCanMakeTheSameAngelBlinkTheSameCreatureTwice(bool client)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), carol: new());
        var angel = game.Place(game.Alice, "Restoration Angel");
        var target = game.Place(game.Alice, "Elvish Visionary");
        game.Place(game.Alice, "Kobolds of Kher Keep");
        var returns = game.Record<CardMovedEvent>();
        var script = game.Script(game.Alice);
        var bot = Bot(game.Alice, client);
        for (var i = 0; i < 2; i++)
        {
            game.SetAgent(game.Alice, script);
            var spell = game.Place(game.Alice, "Ephemerate", ZoneType.Hand);
            game.AddMana(game.Alice, "W");
            Assert.True(await game.CastAsync(game.Alice, spell, angel));
            game.SetAgent(game.Alice, bot);
            await game.ResolveAsync();
        }
        Assert.Equal(2, returns.Count(move => move.FromZone == ZoneType.Exile
            && move.ToZone == ZoneType.Battlefield && ReferenceEquals(move.ArrivedCard, target)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyInTheMiddleOfTheCircleMakesItsOwnExit(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var holding = await StartThreeSeatCircle(game, "Banisher Priest");
        var alternative = game.Place(game.Carol, "Kobolds of Kher Keep");
        SeatBots(game, client);
        SandboxGame? fork = null;

        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var old = holding.Ref;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(_ =>
        {
            if (fork is not null || holding.Ref.Incarnation <= old.Incarnation + 1) return;
            fork = SandboxGame.From(game.Players, new GameRandom(1), player => Bot(player, client),
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        });
        await game.ResolveAsync();

        Assert.Empty(trips);
        var copy = Assert.IsType<SandboxGame>(fork);
        Assert.True(copy.State.IsComplete);
        var copyTarget = copy.State.Players.SelectMany(player => player.Zones.Battlefield.GetCards())
            .Single(card => card.InstanceId == alternative.InstanceId);
        var forkTrips = new List<LoopSafetyNetTrippedEvent>();
        copy.Bus.Subscribe<LoopSafetyNetTrippedEvent>(forkTrips.Add);
        await copy.ResumeAsync(PhaseStateType.PreCombatMain, copy.State.Players[0], 1, maxTurns: 1, within: StepStateType.PreCombatMain);
        Assert.Empty(forkTrips);
        Assert.Equal(ZoneType.Exile, copyTarget.Zone);
        Assert.Equal(holding.Ref, Assert.IsAssignableFrom<Card>(copy.State.CardMap[holding.InstanceId]).Ref);
        Assert.Equal(ZoneType.Exile, alternative.Zone);
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 5)]
    [InlineData(true, 5)]
    public async Task ALongCircleAcrossTheTableEndsWhenTheFirstBotCanChangeItsChoice(bool client, int seats)
    {
        using var game = new TestGame(carol: new(), dave: new(), erin: seats == 5 ? new() : null);
        var third = Relay(game.Carol, CardSubtype.Warrior, CardSubtype.Knight);
        var fourth = Relay(game.Players[3], CardSubtype.Rogue, CardSubtype.Wizard);
        game.Place(game.Carol, third);
        game.Place(game.Players[3], fourth);
        var first = await Hold(game, game.Alice, CardSubtype.Cleric, CardSubtype.Warrior, third);
        var second = await Hold(game, game.Bob, CardSubtype.Knight, CardSubtype.Rogue, fourth);
        var outsider = game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Harmless cleric", "", 0, 1).WithSubtypes(CardSubtype.Cleric).Build(), game.Bob));
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        var fifth = seats == 5 ? game.Players[4] : game.Players[3];
        var starter = Relay(fifth, CardSubtype.Wizard, CardSubtype.Cleric);
        await game.EnterAsync(fifth, starter);
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.Equal(ZoneType.Exile, outsider.Zone);
        foreach (var card in new[] { first, second, third, fourth, starter })
            Assert.Single(moves, move => ReferenceEquals(move.ArrivedCard, card)
                && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSecondChoiceCanStartAnotherCircleBeforeTheBotFindsAnExit(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var firstHeld = Relay(game.Carol, CardSubtype.Cleric, CardSubtype.Wizard);
        var secondHeld = Relay(game.Players[3], CardSubtype.Cleric, CardSubtype.Wizard);
        game.Place(game.Carol, firstHeld);
        game.Place(game.Players[3], secondHeld);
        var first = await Hold(game, game.Bob, CardSubtype.Knight, CardSubtype.Cleric, firstHeld);
        var second = await Hold(game, game.Carol, CardSubtype.Knight, CardSubtype.Cleric, secondHeld);
        var outsider = game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Harmless knight", "", 0, 1).WithSubtypes(CardSubtype.Knight).Build(), game.Bob));
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        var starter = await game.EnterAsync(game.Alice, Relay(game.Alice, CardSubtype.Wizard, CardSubtype.Knight));
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.Equal(ZoneType.Exile, outsider.Zone);
        Assert.Equal(2, moves.Count(move => ReferenceEquals(move.ArrivedCard, starter)
            && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield));
        foreach (var card in new[] { first, second, firstHeld, secondHeld })
            Assert.Single(moves, move => ReferenceEquals(move.ArrivedCard, card)
                && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield);
    }

    [Fact]
    public async Task AGameSavedAtAHumanPromptInTheCircleKeepsTheBotsNextChoice()
    {
        const int seed = 87;
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var incoming = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => incoming.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 5, rng: new GameRandom(seed));

        var source = Assert.Single(live.Alice.Zones.Hand.GetCards(), card => card.Name == "Banisher Priest");
        var second = Assert.Single(live.Bob.Zones.Hand.GetCards(), card => card.Name == "Banisher Priest");
        var held = Assert.Single(live.Seats[2].Zones.Battlefield.GetCards(), card => card.Name == "Banisher Priest");
        var prompt = await Next(live, incoming);
        var selected = false;
        while (true)
        {
            GameCommand action;
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                var choosingFirst = prompt.PlayerId == live.Alice.Id;
                var target = choosingFirst ? held : source;
                Assert.Contains(prompt.Candidates!, candidate => candidate.InstanceId == target.InstanceId);
                if (choosingFirst && selected) break;
                selected |= choosingFirst;
                action = new ChooseTargetsCommand([target.InstanceId]);
            }
            else
            {
                var spell = prompt.PlayerId == live.Alice.Id ? source : second;
                action = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell) : Plain(live, prompt);
            }
            prompt = await Answer(live, incoming, prompt, action);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            table => table.SubscribePrompts(offer => restored.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
        var replayPrompt = await Next(replay, restored);
        while (restored.Reader.TryRead(out var later)) replayPrompt = later;
        Assert.Equal(prompt.ExpectedKinds, replayPrompt.ExpectedKinds);
        Assert.Equal(prompt.Candidates!.Select(candidate => candidate.InstanceId),
            replayPrompt.Candidates!.Select(candidate => candidate.InstanceId));
        Assert.Equal(await Finish(live, incoming, prompt), await Finish(replay, restored, replayPrompt));

        async Task<string[]> Finish(GameFacade table, Channel<PromptDto> offers, PromptDto offer)
        {
            var outsider = Assert.Single(table.Seats[3].Zones.Battlefield.GetCards(), card => card.Name == "Kobolds of Kher Keep");
            var moves = new List<string>();
            table.EventBus.Subscribe<CardMovedEvent>(move => moves.Add($"{move.ArrivedCard.InstanceId} {move.FromZone} {move.ToZone}"));
            var answer = new ChooseTargetsCommand([held.InstanceId]);
            offer = await Answer(table, offers, offer, answer);
            while (outsider.Zone != ZoneType.Exile)
            {
                var command = offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([source.InstanceId]) : Plain(table, offer);
                offer = await Answer(table, offers, offer, command);
            }
            return moves.ToArray();
        }

        static GameFacade Position()
        {
            var casting = new Seat(Hand: ["Banisher Priest"], Battlefield: ["Plains", "Plains", "Plains"]);
            var table = LiveTable.Create(casting, casting, new Seat(Battlefield: ["Banisher Priest"]),
                new Seat(Battlefield: ["Kobolds of Kher Keep"])).Facade;
            table.ReplaceAgent(table.Seats[2].Id, Bot(table.Seats[2], client: true));
            table.ReplaceAgent(table.Seats[3].Id, Bot(table.Seats[3], client: false));
            return table;
        }

        static GameCommand Plain(GameFacade table, PromptDto offer) =>
            offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(table, offer);

        static async Task<PromptDto> Next(GameFacade table, Channel<PromptDto> offers)
        {
            var next = offers.Reader.ReadAsync().AsTask();
            Assert.Same(next, await Task.WhenAny(next, table.FullGameTask!).WaitAsync(HangGuard.Bound));
            return await next;
        }

        static async Task<PromptDto> Answer(GameFacade table, Channel<PromptDto> offers, PromptDto offer, GameCommand action)
        {
            await table.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(table, offers);
        }
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AReturningCloneCanChangeItsCopyChoice(bool client, bool hasAlternative)
    {
        using var game = new TestGame(carol: new());
        var held = game.Place(game.Carol, "Banisher Priest");
        game.Script(game.Bob).QueueTargets([held]);
        var holding = await game.EnterAsync(game.Bob, "Banisher Priest");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, held.Zone);

        if (hasAlternative) game.Place(game.Carol, "Kobolds of Kher Keep");
        var clone = game.Place(game.Alice, "Clone", ZoneType.Hand);
        game.AddMana(game.Alice, "3U");
        Assert.True(await game.CastAsync(game.Alice, clone));
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.Single(moves, move => ReferenceEquals(move.ArrivedCard, clone)
            && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield);
        Assert.Equal(hasAlternative ? ZoneType.Battlefield : ZoneType.Graveyard, clone.Zone);
        if (hasAlternative)
            Assert.Equal("Kobolds of Kher Keep", game.Services.Effects.Compute((Permanent)clone).Name);
        Assert.Equal(ZoneType.Battlefield, holding.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACircleNobodyCanLeaveKeepsTheChoicesOfItsFirstRoundOnly(bool client)
    {
        using var game = new TestGame(carol: new());
        await StartThreeSeatCircle(game, "Banisher Priest");
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var longest = LongestChain(game);
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 200, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Single(trips);
        Assert.Equal(3, longest());
    }

    [Fact]
    public async Task ALongChainOfDifferentChoicesStopsGrowingAndItsCopyCanBeRenamed()
    {
        const int choices = BotChoiceCircle.MaxLength + 10;
        using var game = new TestGame();
        var crowd = Enumerable.Range(0, choices).Select(_ => game.Place(game.Alice, "Kobolds of Kher Keep")).ToArray();
        var target = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 1, 1, new TargetRules())
        { Description = "target creature" };
        game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Revolving door", "")
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
                new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { Noun = ReturnNoun.ThatCard },
                Seq.Of(target))).Build(), game.Alice));
        foreach (var card in crowd.Append(crowd[0])) game.Script(game.Alice).QueueTargets([card]);

        var longest = LongestChain(game);
        var resolved = 0;
        Majik.Core.Game.Game? copy = null;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(_ =>
        {
            if (++resolved == choices - 1)
                (copy, var _) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        });
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: choices, stackDepthLimit: null);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        Assert.Equal(BotChoiceCircle.MaxLength, longest());
        Assert.NotNull(copy);
        SeatCanonicalForm.Apply(copy);
    }

    [Fact]
    public async Task ARenamedCopyInTheMiddleOfTheCircleStillFindsTheExit()
    {
        using var game = new TestGame(carol: new(), dave: new());
        await StartThreeSeatCircle(game, "Banisher Priest");
        SeatBots(game, client: true);
        Majik.Core.Game.Game? copy = null;
        var resolved = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(_ =>
        {
            if (++resolved != 20) return;
            game.Place(game.Players[3], "Kobolds of Kher Keep");
            (copy, var _) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        });
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.NotNull(copy);
        SeatCanonicalForm.Apply(copy);
        var trips = new List<LoopSafetyNetTrippedEvent>();
        copy.Services.EventBus.Subscribe<LoopSafetyNetTrippedEvent>(trips.Add);
        var driver = copy.Drive(copy.Players.ToDictionary(player => player, player => Bot(player, client: true)), new GameRandom(81));
        using (driver.Open()) await driver.PriorityRoundAsync();

        Assert.Empty(trips);
        Assert.Contains(copy.Players[3].Zones.Exile.GetCards(), card => card.Name == "Kobolds of Kher Keep");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreatureThatReturnsItselfRemembersTheChoiceOfTheTriggerStillResolving(bool client)
    {
        using var game = new TestGame();
        var target = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, new TargetRules())
        { Description = "target creature you control" };
        var spinner = game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Creature("Spinner", "{4}{G}", client ? 0 : 6, client ? 1 : 6)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"),
                new EffectDef.ExileThenReturn(new Affected.Target(0), ReturnTime.Now, ReturnedUnder.Owner) { Noun = ReturnNoun.ThatCard },
                Seq.Of(target))).Build(), game.Alice), ZoneType.Hand);
        // The engine's bot returns its best creature first and the client's its worst. The first pick has to be the source.
        var other = game.Place(game.Alice, client ? "Serra Angel" : "Kobolds of Kher Keep");
        game.AddMana(game.Alice, "4G");
        Assert.True(await game.CastAsync(game.Alice, spinner));
        SeatBots(game, client);

        var trips = game.Record<LoopSafetyNetTrippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.Contains(moves, move => ReferenceEquals(move.ArrivedCard, spinner) && move.FromZone == ZoneType.Exile);
        Assert.Contains(moves, move => ReferenceEquals(move.ArrivedCard, other) && move.FromZone == ZoneType.Exile);
    }

    private static Func<int> LongestChain(TestGame game)
    {
        var longest = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(fired =>
            longest = Math.Max(longest, (fired.Ability as TriggeredAbility)?.Firing.ChoiceCircle?.Length ?? 0));
        return () => longest;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepeatableDamageAbilityCanChooseTheSamePlayerFiveTimes(bool client)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Goblin Bombardment");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        game.SetAgent(game.Alice, Bot(game.Alice, client));

        for (var i = 0; i < 5; i++)
        {
            Assert.True(await game.ActivateAsync(game.Alice, ability, game.Bob));
            await game.ResolveAsync();
        }
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoProliferationsCanChooseTheSamePermanent(bool client)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Yawgmoth, Thran Physician");
        var ours = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        ours.Counters.Add(CounterType.PlusOnePlusOne, 1);
        theirs.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>(),
            ProliferateActivationPolicy.OnlyProliferates);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp", ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, client));

        for (var i = 0; i < 2; i++)
        {
            game.AddMana(game.Alice, "BB");
            Assert.True(await game.ActivateAsync(game.Alice, ability));
            await game.ResolveAsync();
        }
        Assert.Equal(3, ours.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, theirs.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static Card Relay(Player player, CardSubtype body, CardSubtype victim)
    {
        var targets = new TargetSpec(Selector.Permanents(ObjectFilter.Is(victim)), 1, 1, new TargetRules(NotItsSource: true))
        { Description = $"target {victim} creature" };
        var exile = new EffectDef.Exile(new Affected.Target(0)) { UntilSourceLeaves = "this creature" };
        var definition = CardDefinition.Creature($"{body} relay", "{1}{W}{W}", 2, 2).WithSubtypes(body)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), exile, Seq.Of(targets))).Build();
        return (Card)DefinitionBuild.Build(definition, player);
    }

    private static async Task<Card> Hold(TestGame game, Player player, CardSubtype body, CardSubtype victim, Card held)
    {
        game.Script(player).QueueTargets([held]);
        var holder = await game.EnterAsync(player, Relay(player, body, victim));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, held.Zone);
        return holder;
    }

    private static async Task<Card> StartThreeSeatCircle(TestGame game, string name)
    {
        // A Werefox can only hold a non-Fox. The other two cards in that circle can hold it.
        var other = name == "Werefox Bodyguard" ? "Banisher Priest" : name;
        var held = game.Place(game.Carol, other);
        game.Script(game.Bob).QueueTargets([held]);
        game.Script(game.Bob).QueueYesNo(true);
        var holding = await game.EnterAsync(game.Bob, name);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, held.Zone);

        var third = game.Place(game.Alice, other, ZoneType.Hand);
        game.AddMana(game.Alice, "1WW");
        Assert.True(await game.CastAsync(game.Alice, third));
        return holding;
    }

    private static void SeatBots(TestGame game, bool client)
    {
        foreach (var player in game.Players) game.SetAgent(player, Bot(player, client));
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? BotSeat.Create(player, "Default", 1, "heuristic") : new HeuristicBotAgent();
}
