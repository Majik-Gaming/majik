using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A creature's own static ability under "as long as" that gives power and toughness, keywords and one quoted triggered
/// ability (CR 604.1, 611.3a, 613.1f, 613.6), with "you control your commander" (CR 903.3) as the condition, in real games.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ConditionalSelfStaticInAGameTests
{
    private const string Isamaru = "Isamaru, Hound of Konda";

    private const string Lieutenant = "Lieutenant — As long as you control your commander, this creature gets +2/+2 and has flying"
        + " and \"Whenever this creature deals combat damage to a player, draw a card.\"";

    private const string Dies = "As long as you control your commander, this creature has \"When this creature dies, draw a card.\"";

    private static readonly ConditionalSelfStaticFamily Family = new();

    /// <summary>A 3/5 whose one line is <paramref name="line"/>, built from the family's reading of it.</summary>
    internal static Permanent Fixture(TestGame game, Player player, string line, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(player, Built(player, line), zone);

    private static Permanent Built(Player player, string line)
    {
        var row = new CardEntity { Name = "Fixture Lieutenant", TypeLine = "Creature — Dragon", OracleText = line };
        var reading = Family.Read(row, PrintedLines.Of(row)[1])!;
        var definition = CardDefinition.Creature(row.Name, "{4}", 3, 5).WithSubtype(CardSubtype.Dragon);
        foreach (var ability in Family.DefineOn(row, reading)!) definition.WithAbility(ability);
        return (Permanent)DefinitionBuild.Build(definition.Build(), player);
    }

    private static TestGame Commanders(int seats = 2, params string[] extra)
    {
        TestSeat Seat() => new(Deck: ["Forest", "Forest", "Forest", "Forest"], Commanders: [Isamaru, .. extra]);
        return new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null, format: GameFormat.Commander);
    }

    private static Permanent Commander(TestGame game, Player player, int at = 0) => (Permanent)game.CommandersOf(player)[at];

    private static void ExpectHeld(Permanent card, bool held, string because = "")
    {
        StaticBonusProof.Stats(card).Should().Be(held ? (5, 7) : (3, 5), because);
        card.HasEffectiveKeyword("Flying").Should().Be(held, because);
        card.Abilities.OfType<ITriggeredAbility>().Should().HaveCount(held ? 1 : 0, because);
    }

    private static async Task<int> Hits(TestGame game, Permanent card, Player defender)
    {
        var hand = card.Controller!.Zones.Hand.Count;
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(defender, 1, card, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();
        return card.Controller!.Zones.Hand.Count - hand;
    }

    [Fact]
    public async Task TheBonusAndTheAbilityComeAndGoWithTheCommander()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        ExpectHeld(card, false, "the commander is in the command zone");
        (await Hits(game, card, game.Bob)).Should().Be(0);

        game.Place(game.Alice, Commander(game, game.Alice));
        ExpectHeld(card, true);
        (await Hits(game, card, game.Bob)).Should().Be(1);

        game.Leave(Commander(game, game.Alice), ZoneType.Exile);
        ExpectHeld(card, false);
        game.Services.Zones.MoveCard(Commander(game, game.Alice), ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        ExpectHeld(card, true, "one grant, not a second beside the first (CR 400.7)");
    }

    [Fact]
    public void AnOpponentsCommanderDoesNotCount()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        var theirs = game.Place(game.Bob, Commander(game, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));

        theirs.Controller.Should().BeSameAs(game.Alice);
        ExpectHeld(card, false, "your commander is one you own (CR 903.3)");
    }

    [Fact]
    public async Task ControlOfTheCreatureOrTheCommanderDecidesWhoseIsAsked()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        var mine = game.Place(game.Alice, Commander(game, game.Alice));
        ExpectHeld(card, true);

        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Bob));
        ExpectHeld(card, false, "you no longer control your commander (CR 109.5)");
        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Alice));
        ExpectHeld(card, true);

        game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
        ExpectHeld(card, false, "Bob's commander is asked, and it is not there");
        game.Place(game.Bob, Commander(game, game.Bob));
        ExpectHeld(card, true);
        (await Hits(game, card, game.Alice)).Should().Be(1, "the ability is the new controller's (CR 113.8)");
    }

    [Fact]
    public void PartnerCommandersGiveTheBonusOnce()
    {
        using var game = Commanders(2, "Grizzly Bears");
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice, 1));
        ExpectHeld(card, true, "either of the two is your commander (CR 903.3)");
        game.Place(game.Alice, Commander(game, game.Alice));
        ExpectHeld(card, true);
    }

    [Fact]
    public async Task ATriggerOnTheStackResolvesAfterTheCommanderLeaves()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        var hand = game.Alice.Zones.Hand.Count;
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(game.Bob, 1, card, combat: true, events: game.Services.EventBus);
        game.Services.Triggers.PendingCount.Should().Be(1);

        game.Script(game.Alice).QueueYesNo(false);
        game.Leave(Commander(game, game.Alice), ZoneType.Exile);
        ExpectHeld(card, false);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + 1, "it exists apart from its source (CR 113.7a)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LosingAllAbilitiesRemovesTheWholeStaticInEitherOrder(bool lossFirst)
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        if (lossFirst) game.Services.Effects.Register(AbilityEffects.LoseAll(card));
        game.Place(game.Alice, Commander(game, game.Alice));
        if (!lossFirst) game.Services.Effects.Register(AbilityEffects.LoseAll(card));

        ExpectHeld(card, false, "the static starts in layer 6, where it is lost (CR 613.1f, 613.6)");
    }

    [Fact]
    public void ACopyAsksForItsOwnControllersCommander()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        using var scope = game.Game.EnterScope();
        var copy = (Permanent)TokenFactory.CreateCopies(card, game.Bob, 1, game.Services.Zones).Single();

        ExpectHeld(copy, false, "Bob controls no commander of their own (CR 707.2, 109.5)");
        game.Place(game.Bob, Commander(game, game.Bob));
        ExpectHeld(copy, true);
        ExpectHeld(card, true);
    }

    [Fact]
    public async Task ACreatureThatLeavesAndReturnsHasOneGrant()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        game.Leave(card, ZoneType.Graveyard);
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);

        ExpectHeld(card, true);
        (await Hits(game, card, game.Bob)).Should().Be(1, "one ability, so one draw (CR 400.7)");
    }

    [Fact]
    public async Task AnEntryAbilityIsThereWhenArrivalsThatIncludeTheCommanderAreMatched()
    {
        using var game = Commanders();
        const string line = "As long as you control your commander, this creature has \"When this creature enters, draw a card.\"";
        var card = Fixture(game, game.Alice, line, ZoneType.Hand);
        var commander = Commander(game, game.Alice);
        var hand = game.Alice.Zones.Hand.Count;
        using var scope = game.Game.EnterScope();

        game.Services.Zones.MoveCardsTo([new(commander, ZoneType.Battlefield, game.Alice), new(card, ZoneType.Battlefield, game.Alice)]);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand, "the card left the hand and drew one as it entered (CR 603.6a)");
    }

    [Fact]
    public async Task APlayerLeavingWithTheTriggerOnTheStackLeavesTheOtherSeatsRight()
    {
        using var game = Commanders(seats: 4);
        var mine = Fixture(game, game.Alice, Lieutenant);
        var theirs = Fixture(game, game.Bob, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        game.Place(game.Bob, Commander(game, game.Bob));
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(game.Carol, 1, mine, combat: true, events: game.Services.EventBus);
        game.Services.Triggers.PendingCount.Should().Be(1);

        var leaving = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await leaving;

        game.Alice.HasLost.Should().BeTrue();
        ExpectHeld(theirs, true, "another seat's static is its own (CR 800.4a)");
        (await Hits(game, theirs, game.Carol)).Should().Be(1);
    }

    [Fact]
    public async Task AForkWithTheGrantActiveHasItsOwnAbility()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        using var scope = game.Game.EnterScope();

        var fork = Core.Simulation.GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.CardMap[card.InstanceId];
        ExpectHeld(copy, true);
        copy.Abilities.OfType<ITriggeredAbility>().Single().Should().NotBeSameAs(card.Abilities.OfType<ITriggeredAbility>().Single());

        var hand = game.Alice.Zones.Hand.Count;
        game.Leave(card, ZoneType.Graveyard);
        ExpectHeld(copy, true, "the fork keeps its own creature");
        game.Alice.Zones.Hand.Count.Should().Be(hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeathAbilityLooksBackWhenTheCommanderDiesInTheSameEvent(bool commanderFirst)
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Dies);
        var commander = game.Place(game.Alice, Commander(game, game.Alice));
        game.Script(game.Alice).QueueYesNo(false);
        var hand = game.Alice.Zones.Hand.Count;
        using var scope = game.Game.EnterScope();

        game.Services.Zones.MoveCardsTo(commanderFirst
            ? [new(commander, ZoneType.Graveyard), new(card, ZoneType.Graveyard)]
            : [new(card, ZoneType.Graveyard), new(commander, ZoneType.Graveyard)]);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + 1, "it had the ability just before the event (CR 603.10a)");
    }

    [Fact]
    public async Task ADeathAfterTheCommanderHasLeftDrawsNothing()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Dies);
        var commander = game.Place(game.Alice, Commander(game, game.Alice));
        game.Script(game.Alice).QueueYesNo(false);
        var hand = game.Alice.Zones.Hand.Count;

        game.Leave(commander, ZoneType.Exile);
        game.Leave(card, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand);
    }

    [Fact]
    public async Task TheAbilityChangesHandsWhileTheConditionStaysTrue()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        game.Place(game.Alice, Commander(game, game.Alice));
        game.Place(game.Bob, Commander(game, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
        ExpectHeld(card, true);
        var hand = game.Alice.Zones.Hand.Count;

        (await Hits(game, card, game.Alice)).Should().Be(1, "Bob draws (CR 113.8)");
        game.Alice.Zones.Hand.Count.Should().Be(hand);
    }

    [Fact]
    public void AFaceDownCommanderCountsAndACopyOfItDoesNot()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        var commander = (Permanent)game.Place(game.Alice, Commander(game, game.Alice));
        using var scope = game.Game.EnterScope();
        var copy = TokenFactory.CreateCopies(commander, game.Alice, 1, game.Services.Zones).Single();
        commander.MarkFaceDown();
        ExpectHeld(card, true, "being a commander is no characteristic (CR 903.3, 708.2)");

        game.Leave(commander, ZoneType.Exile);
        copy.Zone.Should().Be(ZoneType.Battlefield);
        ExpectHeld(card, false, "a copy of a commander is not one (CR 707.2, 903.3)");
    }

    [Fact]
    public void AForkFiresItsOwnAbilityAndLosesItAlone()
    {
        using var game = Commanders();
        var card = Fixture(game, game.Alice, Lieutenant);
        var commander = game.Place(game.Alice, Commander(game, game.Alice));
        using var scope = game.Game.EnterScope();
        var fork = Core.Simulation.GameStateCloner.Clone(game.Players);
        var other = fork.Players[0].Game!;
        var copy = (Permanent)fork.CardMap[card.InstanceId];
        using (other.EnterScope())
        {
            DamageFunnel.Deal(fork.Players[1], 1, copy, combat: true, events: other.Services.EventBus);
            other.Services.Triggers.PendingCount.Should().Be(1);
            other.Services.Zones.MoveCard((Card)fork.CardMap[commander.InstanceId], ZoneType.Battlefield, ZoneType.Exile);
            ExpectHeld(copy, false);
        }
        game.Services.Triggers.PendingCount.Should().Be(0);
        ExpectHeld(card, true);
    }

    [Fact]
    public async Task TheGrantedDrawReplaysFromTheCombatStack()
    {
        const int seed = 4127;
        const string line = "As long as you control an artifact, this creature gets +2/+2 and has \"Whenever this creature attacks, draw a card.\"";
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attack = await Until(game, prompts.Reader, prompt => prompt.AttackOptions is not null);
        await Submit(game, attack, new DeclareAttackersCommand([new(Of(game).InstanceId, game.Bob.Id)]));
        var draw = await Until(game, prompts.Reader, prompt => IsDraw(game, prompt, 1));
        var before = game.Alice.Zones.Hand.Count;
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;

        replay.LiveStack.Count.Should().Be(1);
        Of(replay).InstanceId.Should().Be(Of(game).InstanceId);
        StaticBonusProof.Stats(Of(replay)).Should().Be(StaticBonusProof.Stats(Of(game))).And.Be((5, 7));
        await Submit(replay, restored, new PassPriorityCommand());
        await Until(replay, replayPrompts.Reader, prompt => IsDraw(replay, prompt, 0));
        replay.Alice.Zones.Hand.Count.Should().Be(before + 1);
        await Submit(game, draw, new PassPriorityCommand());
        await Until(game, prompts.Reader, prompt => IsDraw(game, prompt, 0));
        game.Alice.Zones.Hand.Count.Should().Be(before + 1);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var facade = LiveTable.Create(new Seat(Battlefield: ["Sol Ring"]), new Seat()).Facade;
            facade.Place(facade.Alice, Built(facade.Alice, line), ZoneType.Battlefield);
            return facade;
        }

        static Permanent Of(GameFacade facade) =>
            (Permanent)facade.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Fixture Lieutenant");

        static bool IsDraw(GameFacade facade, PromptDto prompt, int stack) => prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
            && facade.CurrentPhase == Core.StateMachine.StepStateType.DeclareAttackers && facade.LiveStack.Count == stack;

        static async Task<PromptDto> Until(GameFacade facade, ChannelReader<PromptDto> reader, Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (stop(prompt)) return prompt;
                await Submit(facade, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
            }
        }

        static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
            facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    [Theory]
    [InlineData("As long as you're the monarch, this creature gets +2/+2 and has flying.")]
    [InlineData("As long as you're poisoned, this creature gets +2/+2 and has flying.")]
    [InlineData("This creature gets +2/+2 and has flying as long as it's attacking alone.")]
    public void EachOtherConditionUpdatesTheStaticWithoutAnotherEvent(string line)
    {
        using var game = new TestGame();
        var card = Fixture(game, game.Alice, line);
        void Expect(bool held)
        {
            StaticBonusProof.Stats(card).Should().Be(held ? (5, 7) : (3, 5));
            card.HasEffectiveKeyword("Flying").Should().Be(held);
        }
        Expect(false);
        using var scope = game.Game.EnterScope();
        if (line.Contains("monarch", StringComparison.Ordinal))
        {
            game.Game.BecomeMonarch(game.Alice);
            Expect(true);
            game.Game.BecomeMonarch(game.Bob);
        }
        else if (line.Contains("poisoned", StringComparison.Ordinal))
        {
            game.Alice.AddPoisonCounters(1);
            Expect(true);
            return;
        }
        else
        {
            game.SetTurn(game.Alice, Core.StateMachine.StepStateType.DeclareAttackers);
            LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, card));
            Expect(true);
            LiveAttack.End(game.Alice);
        }
        Expect(false);
    }

    [Theory]
    [InlineData("As long as you control your commander, creatures you control have flying.")]
    [InlineData("As long as you control your commander, this creature gets +2/+2 and other creatures you control have flying.")]
    [InlineData("This creature gets +2/+2 as long as you have exactly seven cards in your graveyard.")]
    [InlineData("As long as its power is 4 or greater, this creature has flying.")]
    [InlineData("As long as you control a creature with flying, this creature gets +2/+2.")]
    [InlineData("As long as you control your commander, this creature has \"Whenever nothing reads this, draw.\"")]
    [InlineData("As long as you control your commander, this creature gets +2/+2 and has \"Whenever this creature attacks, draw a card.\""
        + " and \"Whenever this creature blocks, draw a card.\"")]
    [InlineData("Max speed — This creature gets +2/+2 as long as it's enchanted.")]
    [InlineData("Boast — This creature gets +2/+2 as long as it's enchanted.")]
    [InlineData("I — This creature gets +2/+2 as long as it's enchanted.")]
    public void ALineItCannotCarryIsUnread(string text)
    {
        // The line has to be the card's own: any other text is unread whatever it says.
        var row = new CardEntity { Name = "Fixture Lieutenant", TypeLine = "Creature", OracleText = text };
        Family.Read(row, PrintedLines.Of(row)[1]).Should().BeNull();
    }

    [Theory]
    [InlineData("As long as you control your commander, this creature gets +2/+2 and has flying.", "first;+2/+2;flying;you control your commander;")]
    [InlineData("Fixture Lieutenant gets +1/+0 and has flying and haste as long as you control an artifact.",
        "last;+1/+0;flying|haste;you control an artifact;")]
    [InlineData("This creature has flying as long as you control your commander.", "last;;flying;you control your commander;")]
    [InlineData("As long as you control a snow land, this creature has trample.", "first;;trample;you control a snow land;")]
    [InlineData("As long as you control a legendary creature, this creature has trample.", "first;;trample;you control a legendary creature;")]
    [InlineData("As long as you control another legendary creature, this creature has trample.", "first;;trample;you control another legendary creature;")]
    public void ALineItReadsPrintsBackAndIsCited(string text, string parameters)
    {
        var row = new CardEntity { Name = "Fixture Lieutenant", TypeLine = "Creature", OracleText = text };
        var reading = Family.Read(row, PrintedLines.Of(row)[1])!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
    }

    [Fact]
    public void AChangedSupertypeImmediatelyChangesTheBonusOnKondasHatamoto()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Konda's Hatamoto");
        var samurai = (Permanent)game.Place(game.Alice, "Devoted Retainer");

        StaticBonusProof.Stats(source).Should().Be((1, 2));
        source.HasEffectiveKeyword("Vigilance").Should().BeFalse();

        using var scope = game.Game.EnterScope();
        // CR 205.4, 613.1d, 613.1f, 613.4c: the bonus reads the Samurai's current supertype.
        game.Services.Effects.Register(TypeEffects.AddSupertype(samurai, CardSupertype.Legendary));
        StaticBonusProof.Stats(source).Should().Be((2, 4));
        source.HasEffectiveKeyword("Vigilance").Should().BeTrue();

        game.Services.Effects.Register(TypeEffects.RemoveSupertype(samurai, CardSupertype.Legendary));
        StaticBonusProof.Stats(source).Should().Be((1, 2));
        source.HasEffectiveKeyword("Vigilance").Should().BeFalse();

        // The source answers its own question. The harness fails the test on a layer pass that enters itself.
        game.Services.Effects.Register(TypeEffects.AddSupertype(source, CardSupertype.Legendary));
        StaticBonusProof.Stats(source).Should().Be((2, 4));
        source.HasEffectiveKeyword("Vigilance").Should().BeTrue();
    }

    [Fact]
    public void AnAbilityWordIsKeptAndPrintedBack()
    {
        var row = new CardEntity { Name = "Fixture Lieutenant", TypeLine = "Creature", OracleText = Lieutenant };
        var reading = Family.Read(row, PrintedLines.Of(row)[1])!;
        reading.Rest.Should().Be("Lieutenant");
        Family.TryRender(reading).Should().Be(Lieutenant);
    }

    [Theory]
    [InlineData("two quotes")]
    [InlineData("a group that reads abilities")]
    [InlineData("reads power")]
    public void TheGateStillRefuses(string shape)
    {
        var draws = new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, "this creature"),
            new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var (affects, added) = shape switch
        {
            "two quotes" => (Selector.SourceMatching(ObjectFilter.YouControlYourCommander), new AbilityDef[] { draws, draws }),
            "a group that reads abilities" => (Selector.Permanents(ObjectFilter.YouControl & ObjectFilter.HasKeyword("Flying")), [draws]),
            _ => (Selector.SourceMatching(ObjectFilter.PowerAtLeast(4)), [draws]),
        };
        var definition = CardDefinition.Creature("Fixture Lieutenant", "{4}", 3, 5).WithAbility(new AbilityDef.Static(
            ContinuousEffectDef.Of(affects, new LayerPart.Abilities(AbilityChange.Add(added))))).Build();
        using var game = new TestGame();

        var build = () => DefinitionBuild.Build(definition, game.Alice);

        build.Should().Throw<NotSupportedException>();
    }

    // Each permanent's static is asked about itself alone: the reads grow no faster than the battlefield, and a repeated
    // read with nothing changed allocates nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(40)]
    public void ARepeatedReadWithNothingChangedAllocatesNothing(int count)
    {
        using var game = Commanders();
        var cards = Enumerable.Range(0, count).Select(_ => Fixture(game, game.Alice, Lieutenant)).ToArray();
        game.Place(game.Alice, Commander(game, game.Alice));
        foreach (var card in cards) ExpectHeld(card, true);
        using var scope = game.Game.EnterScope();
        foreach (var card in cards) ((Creature)card).GetEffectivePower();

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++)
                foreach (var card in cards) ((Creature)card).GetEffectivePower();
        }).AtMost(0);

    }
}
