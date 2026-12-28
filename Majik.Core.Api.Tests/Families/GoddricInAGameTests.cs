using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Goddric, Cloaked Reveler: under its Celebration condition it is a Dragon with base power and toughness 4/4, flying and a
/// quoted activated ability, and loses every other creature type (CR 205.1a, 613.1d, 613.1f, 613.4b, 613.6), in real games.
/// </summary>
[Trait("Category", "Guard")]
public sealed class GoddricInAGameTests
{
    private const string Name = "Goddric, Cloaked Reveler";

    private static Permanent Goddric(TestGame game, Player player) => (Permanent)game.Place(player, Name);

    // Nonland entries under the player's control (CR 400.7).
    private static void Celebrate(TestGame game, Player player, int entries = 2)
    {
        for (var i = 0; i < entries; i++) game.Enter(player, "Memnite");
    }

    private static Permanent Drake(TestGame game, Player player) => (Permanent)game.Place(player,
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Drake", "{4}", 2, 2)
            .WithSubtype(CardSubtype.Dragon).Build(), player));

    private static void ExpectDragon(Permanent card, bool dragon, string because = "")
    {
        CurrentCharacteristics.HasSubtype(card, CardSubtype.Dragon).Should().Be(dragon, because);
        CurrentCharacteristics.HasSubtype(card, CardSubtype.Human).Should().Be(!dragon, because);
        CurrentCharacteristics.HasSubtype(card, CardSubtype.Noble).Should().Be(!dragon, because);
        StaticBonusProof.Stats(card).Should().Be(dragon ? (4, 4) : (3, 3), because);
        card.HasEffectiveKeyword("Flying").Should().Be(dragon, because);
        card.HasEffectiveKeyword("Haste").Should().BeTrue("haste is printed and stays (CR 613.1f)");
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(dragon ? 1 : 0, because);
        card.Supertypes.Should().Contain(CardSupertype.Legendary, "a supertype is no creature type (CR 205.1a)");
    }

    private static ActivatedAbility Pump(Permanent card) => card.Abilities.OfType<ActivatedAbility>().Single();

    private static async Task Activate(TestGame game, Player player, Permanent card)
    {
        game.AddMana(player, "R");
        (await game.ActivateAsync(player, Pump(card))).Should().BeTrue();
    }

    private static int Power(Permanent card) => StaticBonusProof.Stats(card).Item1;

    [Fact]
    public void TheSecondEntryTurnsIt()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        ExpectDragon(goddric, false, "nothing has entered");
        Celebrate(game, game.Alice, 1);
        ExpectDragon(goddric, false, "one entry");
        Celebrate(game, game.Alice, 1);
        ExpectDragon(goddric, true);
    }

    [Fact]
    public async Task ItsOwnEntryCountsAndItAttacksAtOnce()
    {
        using var game = new TestGame();
        Celebrate(game, game.Alice, 1);

        var goddric = (Permanent)game.Enter(game.Alice, Name);

        ExpectDragon(goddric, true, "its own entry is the second (CR 603.6a)");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(goddric, game.Bob)]));
        // The rest of this turn: a new turn would count its entries from zero.
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        game.Bob.LifeTotal.Should().Be(16, "haste lets it attack the turn it entered (CR 702.10b)");
    }

    [Fact]
    public async Task ItKeepsItsCardTypesAndSubtypesThatAreNoCreatureType()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var anchor = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Artifact], subtypes: [CardSubtype.Vehicle]))), Layer.Type, anchor));

        Celebrate(game, game.Alice);

        ExpectDragon(goddric, true);
        CurrentCharacteristics.HasType(goddric, CardType.Artifact).Should().BeTrue("CR 205.1b");
        CurrentCharacteristics.HasType(goddric, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Vehicle).Should().BeTrue("an artifact type is kept (CR 205.1a)");
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheAbilityPumpsEveryDragonYouControlAsItResolves(int seats)
    {
        using var game = new TestGame(new(), new(), seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        var theirs = Drake(game, game.Bob);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Celebrate(game, game.Alice);

        await Activate(game, game.Alice, goddric);
        await game.ResolveAsync();
        await Activate(game, game.Alice, goddric);
        await game.ResolveAsync();
        var late = Drake(game, game.Alice);

        Power(goddric).Should().Be(6, "it is a Dragon itself");
        Power(drake).Should().Be(4);
        Power(bears).Should().Be(2, "no Dragon");
        Power(theirs).Should().Be(2, "not yours (CR 109.5)");
        Power(late).Should().Be(2, "the group is fixed as it resolves (CR 611.2c)");
        ExpectDragonKeepsPt(goddric);

        static void ExpectDragonKeepsPt(Permanent card) =>
            StaticBonusProof.Stats(card).Should().Be((6, 4), "base 4/4 and twice +1/+0 (CR 613.4b, 613.4c)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ControlChangingBeforeItResolvesLeavesTheActivatorsDragons(int seats)
    {
        using var game = new TestGame(new(), new(), seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        var theirs = Drake(game, game.Bob);
        Celebrate(game, game.Alice);
        await Activate(game, game.Alice, goddric);

        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(goddric, game.Bob));
        ExpectDragon(goddric, false, "Bob has had no entry: the condition is false for its controller (CR 109.5)");
        await game.ResolveAsync();

        Power(drake).Should().Be(3, "the ability was Alice's (CR 113.7a, 109.4)");
        Power(goddric).Should().Be(3, "it is no Dragon as the ability resolves (CR 608.2h)");
        Power(theirs).Should().Be(2);
    }

    [Fact]
    public async Task ItsNewControllerActivatesForTheirOwnDragons()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var mine = Drake(game, game.Alice);
        var theirs = Drake(game, game.Bob);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(goddric, game.Bob));
        Celebrate(game, game.Alice);
        ExpectDragon(goddric, false, "Alice's entries are not Bob's");
        Celebrate(game, game.Bob);
        ExpectDragon(goddric, true);

        await Activate(game, game.Bob, goddric);
        await game.ResolveAsync();

        Power(theirs).Should().Be(3, "Bob's Dragons (CR 109.5, 113.8)");
        Power(goddric).Should().Be(5);
        Power(mine).Should().Be(2);
    }

    [Fact]
    public async Task TheAbilityResolvesWhenGoddricHasLeft()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        Celebrate(game, game.Alice);
        await Activate(game, game.Alice, goddric);

        game.Leave(goddric, ZoneType.Graveyard);
        await game.ResolveAsync();

        Power(drake).Should().Be(3, "it exists apart from its source (CR 113.7a)");
    }

    [Fact]
    public void LosingAllAbilitiesLaterKeepsTheDragonAndTakesWhatItGave()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        Celebrate(game, game.Alice);

        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(goddric));

        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Dragon).Should().BeTrue("the effect began in layer 4 (CR 613.6)");
        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Human).Should().BeFalse();
        StaticBonusProof.Stats(goddric).Should().Be((4, 4));
        goddric.HasEffectiveKeyword("Flying").Should().BeFalse("the later effect wins in layer 6 (CR 613.7)");
        goddric.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task LosingAllAbilitiesFromAnEarlierSourceLeavesWhatItGivesLater()
    {
        using var game = new TestGame();
        var anchor = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Abilities(AbilityChange.RemoveAll)), Layer.Abilities, anchor));
        var goddric = Goddric(game, game.Alice);

        Celebrate(game, game.Alice);

        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Dragon).Should().BeTrue();
        goddric.HasEffectiveKeyword("Flying").Should().BeTrue("given by the later effect (CR 613.7)");
        goddric.HasEffectiveKeyword("Haste").Should().BeFalse("the printed one is removed");
        await Activate(game, game.Alice, goddric);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABasePowerAndToughnessEffectGoesByTimestamp(bool later)
    {
        using var game = new TestGame();
        var anchor = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        Permanent goddric;
        if (!later)
        {
            game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.PtSet(PtFormula.Of(1, 1))), Layer.PT_SetBase, anchor));
            goddric = Goddric(game, game.Alice);
        }
        else
        {
            goddric = Goddric(game, game.Alice);
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(goddric, 1, 1, untilEndOfTurn: false));
        }
        using (game.Game.EnterScope()) goddric.Counters.Add(CounterType.PlusOnePlusOne, 1);

        Celebrate(game, game.Alice);

        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Dragon).Should().BeTrue();
        StaticBonusProof.Stats(goddric).Should().Be(later ? (2, 2) : (5, 5),
            "the later timestamp sets the base and the counter adds (CR 613.4b, 613.4c, 613.7a)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCreatureTypeGoesByTimestamp(bool later)
    {
        using var game = new TestGame();
        var anchor = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        var every = new ContinuousEffectDef(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            [new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Elf, CardSubtype.Human, CardSubtype.Noble]))],
            DurationDef.WhileAbilityExists);
        Permanent goddric;
        if (!later)
        {
            game.Services.Effects.Register(new DefinedStaticEffect(every, Layer.Type, anchor));
            goddric = Goddric(game, game.Alice);
        }
        else
        {
            goddric = Goddric(game, game.Alice);
            var newer = (Permanent)game.Place(game.Alice, "Fountain of Youth");
            game.Services.Effects.Register(new DefinedStaticEffect(every, Layer.Type, newer));
        }

        Celebrate(game, game.Alice);

        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Dragon).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Human).Should().Be(later, "the later effect decides (CR 613.7)");
    }

    [Fact]
    public async Task ACopyIsAPrintedGoddricAndAsksForItsOwnControllersEntries()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        Celebrate(game, game.Alice);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = (Permanent)TokenFactory.CreateCopies(goddric, game.Bob, 1, game.Services.Zones).Single();

        ExpectDragon(copy, false, "one entry for Bob; the copied values are the printed ones (CR 707.2)");
        Celebrate(game, game.Bob, 1);
        ExpectDragon(copy, true);
        ExpectDragon(goddric, true);
        await Activate(game, game.Bob, copy);
        await game.ResolveAsync();
        Power(copy).Should().Be(5);
        Power(goddric).Should().Be(4);
    }

    [Fact]
    public async Task ADragonEnteringTriggerSeesGoddricEnterAsOne()
    {
        using var game = new TestGame();
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var watcher = CardDefinition.Enchantment("Fixture Watcher", "{4}").WithAbility(new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon), Under: true),
            new EffectDef.Draw(new QuantityDef.Fixed(1))));
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(watcher.Build(), game.Alice));
        var hand = game.Alice.Zones.Hand.Count;
        Celebrate(game, game.Alice, 1);

        game.Enter(game.Alice, Name);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + 1, "it entered as a Dragon (CR 603.6a)");
    }

    [Fact]
    public async Task TheNextTurnItIsAHumanNobleAgain()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(Seat(), Seat());
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        Celebrate(game, game.Alice);
        await Activate(game, game.Alice, goddric);
        await game.ResolveAsync();

        await game.RunTurnAsync(game.Alice, turn: 2);

        ExpectDragon(goddric, false, "no entry this turn (CR 500.1)");
        Power(drake).Should().Be(2, "until end of turn (CR 514.2)");
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("control")]
    public async Task TheBonusChangesInTheMiddleOfCombat(string change)
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (change == "control") Celebrate(game, game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(goddric, game.Bob)]));
        if (change == "entry") game.Script(game.Bob).QueueBlockers(new BlockPlan([new(bears, goddric)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            if (change == "entry")
            {
                Celebrate(game, game.Alice);
                game.Game.Combat!.IsBlocked(goddric).Should().BeTrue("flying gained after blocks changes nothing (CR 509.1h)");
                ExpectDragon(goddric, true);
            }
            else
            {
                game.Services.Effects.Register(ControlEffects.Gain(goddric, game.Bob));
                ExpectDragon(goddric, false);
            }
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        if (change == "entry")
        {
            bears.Zone.Should().Be(ZoneType.Graveyard, "it dealt 4 to the blocker");
            goddric.Zone.Should().Be(ZoneType.Battlefield);
            game.Bob.LifeTotal.Should().Be(20);
        }
        else game.Bob.LifeTotal.Should().Be(20, "a change of control removes it from combat (CR 506.4)");
    }

    [Fact]
    public async Task AForkActivatesAlone()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        Celebrate(game, game.Alice);
        using var scope = game.Game.EnterScope();

        var fork = Core.Simulation.GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.CardMap[goddric.InstanceId];
        ExpectDragon(copy, true);
        Pump(copy).Should().NotBeSameAs(Pump(goddric));
        var other = fork.Players[0].Game!;
        using (other.EnterScope())
        {
            StartingMana.AddManaToPool(fork.Players[0], Core.ValueObjects.ManaCost.Parse("R"));
            var ctx = new ResolutionContext(fork.Players[0], null, null, Array.Empty<IReadOnlyList<object>>());
            foreach (var effect in Pump(copy).Effects) await effect.ExecuteAsync(ctx);
            Power(copy).Should().Be(5);
            Power((Permanent)fork.CardMap[drake.InstanceId]).Should().Be(3);
        }

        Power(goddric).Should().Be(4, "the game is unchanged");
        Power(drake).Should().Be(2);
    }

    [Fact]
    public async Task ASavedGameWithTheAbilityOnTheStackReplays()
    {
        const int seed = 4129;
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var casts = 0;
        var activated = false;
        PromptDto prompt;
        for (var seen = 0; ; seen++)
        {
            seen.Should().BeLessThan(200, "the activation is offered in the first main phase (casts {0}, activated {1})", casts, activated);
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var mine = prompt.PlayerId == game.Alice.Id && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            var memnite = game.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Memnite");
            if (mine && memnite is not null && game.LiveStack.Count == 0)
            {
                casts++;
                await Submit(game, prompt, new CastSpellCommand(memnite.InstanceId, [], null, null));
                continue;
            }
            if (casts == 2 && !activated && game.LiveStack.Count == 0 && prompt.PlayerId == game.Alice.Id
                && Of(game).Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } offered
                && prompt.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == offered.Id) == true)
            {
                activated = true;
                await Submit(game, prompt, new ActivateAbilityCommand(Of(game).InstanceId, Pump(Of(game)).Id));
                continue;
            }
            if (activated && game.LiveStack.Count == 1 && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            await Submit(game, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt));
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;

        replay.LiveStack.Count.Should().Be(1);
        StaticBonusProof.Stats(Of(replay)).Should().Be((4, 4));
        while (replay.LiveStack.Count > 0)
        {
            await Submit(replay, restored, new PassPriorityCommand());
            restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        StaticBonusProof.Stats(Of(replay)).Should().Be((5, 4), "the replayed ability resolves");

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: ["Memnite", "Memnite"], Battlefield: [Name, "Mountain"]), new Seat()).Facade;
        }

        static Permanent Of(GameFacade facade) =>
            (Permanent)facade.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Name);

        static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
            facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task ABotPlaysItsTurnWithGoddric(string strategy)
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        game.Place(game.Alice, "Mountain");
        Celebrate(game, game.Alice);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 865)));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        goddric.IsTapped.Should().BeTrue("the bot attacks an empty board with a 4/4 flyer");
        game.Bob.LifeTotal.Should().BeLessThanOrEqualTo(16);
        goddric.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ANewControllerWhoseConditionAlsoHoldsActivatesForTheirOwnDragons()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var mine = Drake(game, game.Alice);
        var theirs = Drake(game, game.Bob);
        Celebrate(game, game.Alice);
        Celebrate(game, game.Bob);
        await Activate(game, game.Alice, goddric);

        // The grant never stops: the condition is true for both players.
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(goddric, game.Bob));
        ExpectDragon(goddric, true);
        await game.ResolveAsync();
        (Power(mine), Power(theirs), Power(goddric)).Should().Be((3, 2, 4), "the first activation was Alice's (CR 113.8)");

        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, Pump(goddric))).Should().BeFalse("only its controller activates it (CR 602.2)");
        await Activate(game, game.Bob, goddric);
        await game.ResolveAsync();
        (Power(mine), Power(theirs), Power(goddric)).Should().Be((3, 3, 5), "Bob's Dragons (CR 109.5, 113.8)");
    }

    [Fact]
    public void AGroupBonusForDragonsReachesItOnceItIsOne()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Crucible of Fire");
        var goddric = Goddric(game, game.Alice);
        StaticBonusProof.Stats(goddric).Should().Be((3, 3));

        Celebrate(game, game.Alice);

        StaticBonusProof.Stats(goddric).Should().Be((7, 7), "layer 7c reads the type set in layer 4 (CR 613.1d, 613.4c)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALaterTransformationWinsHoweverLateTheConditionTurnsTrue(bool celebrateFirst)
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        if (celebrateFirst) Celebrate(game, game.Alice);
        var aura = (Permanent)game.Place(game.Bob, "Kenrith's Transformation");
        using (game.Game.EnterScope()) aura.AttachTo(goddric);
        if (!celebrateFirst) Celebrate(game, game.Alice);

        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Elk).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(goddric, CardSubtype.Dragon).Should().BeFalse("the static has the permanent's timestamp (CR 613.7a)");
        StaticBonusProof.Stats(goddric).Should().Be((3, 3));
        goddric.HasEffectiveKeyword("Flying").Should().BeFalse();
        goddric.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task LosingItsAbilitiesOrItsTypeInResponseDoesNotStopTheAbility()
    {
        using var game = new TestGame();
        var goddric = Goddric(game, game.Alice);
        var drake = Drake(game, game.Alice);
        Celebrate(game, game.Alice);
        var held = Pump(goddric);
        Celebrate(game, game.Alice, 1);
        Pump(goddric).Should().BeSameAs(held, "a further entry changes nothing");
        await Activate(game, game.Alice, goddric);

        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(AbilityEffects.LoseAll(goddric));
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(goddric));
        }
        await game.ResolveAsync();

        Power(drake).Should().Be(3, "the ability is independent of its source (CR 113.7a)");
        StaticBonusProof.Stats(goddric).Should().Be((4, 4), "no Dragon as it resolves (CR 611.2c)");
    }

    [Fact]
    public void AnEarlierEveryCreatureTypeIsReplaced()
    {
        using var game = new TestGame();
        var anchor = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(subtypes: CreatureTypes.AllSubtypes))), Layer.Type, anchor));
        var goddric = Goddric(game, game.Alice);

        Celebrate(game, game.Alice);

        CreatureTypes.AllSubtypes.Where(type => CurrentCharacteristics.HasSubtype(goddric, type)).Should().Equal(CardSubtype.Dragon);
    }

    // The condition and the animation are asked of each permanent alone: a repeated read allocates nothing, and a layer pass
    // after a change grows no faster than linearly.
    [Fact]
    public void ALayerPassGrowsNoFasterThanTheAnimations()
    {
        var baseline = Measure(0).ForGrowthBaseline();
        _ = Measure(1);
        var small = Measure(10).ForGrowthBaseline();
        Measure(40).AtMost(baseline + (small - baseline) * 4 * 11 / 10,
            $"40 animations against {small} bytes for 10 and {baseline} bytes without any.");

        static AllocationMeasurement.Samples Measure(int count)
        {
            using var game = new TestGame();
            var cards = Enumerable.Range(0, count).Select(_ => Goddric(game, game.Alice)).ToArray();
            var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
            Celebrate(game, game.Alice);
            foreach (var card in cards) ExpectDragon(card, true);
            using var scope = game.Game.EnterScope();
            AllocationMeasurement.MeasureBytes(() => { for (var i = 0; i < 100; i++) Read(); }).AtMost(0);
            return AllocationMeasurement.MeasureBytes(() =>
            {
                bears.Counters.Add(CounterType.PlusOnePlusOne, 1);
                Read();
            });

            void Read()
            {
                bears.GetEffectivePower();
                foreach (var card in cards) ((Creature)card).GetEffectivePower();
            }
        }
    }
}
