using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Two or more nonland permanents entered the battlefield under your control this turn" (Celebration, an ability word,
/// CR 207.2c): a count of entries, not of objects (CR 400.7), judged by whose control each permanent entered under
/// (CR 110.2) and its types as it entered (CR 613), in real games. No case covers phasing in (CR 702.26d): the engine
/// has no phasing yet, and it is no zone change, which is what the count reads.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CelebrationInAGameTests
{
    // 3/1, "+0/+2 as long as two or more nonland permanents entered the battlefield under your control this turn".
    private static Permanent Mice(TestGame game, Player player) => (Permanent)game.Place(player, "Armory Mice");

    private static bool Celebrating(Permanent mice) => StaticBonusProof.Stats(mice) == (3, 3);

    private static Card Arrive(TestGame game, Player player, string name = "Memnite") => game.Enter(player, name);

    private static TriggeredAbilityDef DrawIfCelebrating(TriggerDef when) =>
        new(when, new EffectDef.Draw(new QuantityDef.Fixed(1)))
        {
            If = new ConditionDef.NonlandPermanentsEnteredUnderYourControl(2),
        };

    private static Permanent Watcher(TestGame game, Player player, TriggerDef when)
    {
        var definition = CardDefinition.Enchantment("Fixture Watcher", "{4}").WithAbility(DrawIfCelebrating(when));
        for (var i = 0; i < 4; i++) game.Place(player, "Forest", ZoneType.Library);
        return (Permanent)game.Place(player, (Permanent)DefinitionBuild.Build(definition.Build(), player));
    }

    private static TriggerDef ACreatureEnters => new TriggerDef.ObjectEnters(TriggerPlayer.You,
        ObjectFilter.Is(CardType.Creature), Under: true);

    [Fact]
    public void TheSecondNonlandEntryTurnsItOn()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        Celebrating(mice).Should().BeFalse("nothing has entered this turn");

        Arrive(game, game.Alice);
        Celebrating(mice).Should().BeFalse("one entry");

        Arrive(game, game.Alice);
        Celebrating(mice).Should().BeTrue("two entries (CR 611.3a)");
    }

    [Fact]
    public void LandsDoNotCount()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        Arrive(game, game.Alice, "Forest");
        Arrive(game, game.Alice, "Forest");
        Arrive(game, game.Alice);

        Celebrating(mice).Should().BeFalse("two lands and one nonland");
    }

    [Fact]
    public void APermanentThatLeavesAndReturnsCountsTwice()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var memnite = Arrive(game, game.Alice);
        game.Leave(memnite, ZoneType.Exile);
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(memnite, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        Celebrating(mice).Should().BeTrue("it entered twice (CR 400.7)");
    }

    [Fact]
    public async Task TwoTokensMadeAtOnceCount()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        game.AddMana(game.Alice, "1W");
        var alarm = game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand);
        (await game.CastAsync(game.Alice, alarm)).Should().BeTrue();
        await game.ResolveAsync();

        Celebrating(mice).Should().BeTrue("two tokens entered");
    }

    [Fact]
    public void APermanentWhoseOwnEntryCompletesTheCountHasItAsItEnters()
    {
        using var game = new TestGame();
        Arrive(game, game.Alice);

        var mice = (Permanent)Arrive(game, game.Alice, "Armory Mice");

        Celebrating(mice).Should().BeTrue("its own entry is the second (CR 603.6a)");
    }

    [Fact]
    public async Task ATriggerWithAnIfSeesTheEntryThatMatchesIt()
    {
        using var game = new TestGame();
        Watcher(game, game.Alice, ACreatureEnters);
        var hand = game.Alice.Zones.Hand.Count;

        Arrive(game, game.Alice);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(hand, "one entry (CR 603.4)");

        Arrive(game, game.Alice);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(hand + 1, "the arrival that completes the count matches it");
    }

    [Fact]
    public void APermanentThatLeavesOrChangesControlStillCounts()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var first = (Permanent)Arrive(game, game.Alice);
        var second = (Permanent)Arrive(game, game.Alice);

        using var scope = game.Game.EnterScope();
        game.Leave(first, ZoneType.Graveyard);
        game.Services.Effects.Register(ControlEffects.Gain(second, game.Bob));

        Celebrating(mice).Should().BeTrue("the entries happened");
    }

    [Fact]
    public void TheCountFollowsWhoseControlItEnteredUnder()
    {
        using var game = new TestGame();
        var mine = Mice(game, game.Alice);
        var theirs = Mice(game, game.Bob);
        using var scope = game.Game.EnterScope();
        for (var i = 0; i < 2; i++)
        {
            var card = game.Place(game.Bob, "Memnite", ZoneType.Library);
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Battlefield, game.Alice);
        }

        Celebrating(mine).Should().BeTrue("they entered under Alice's control (CR 110.2)");
        Celebrating(theirs).Should().BeFalse("Bob owns them and no more");
    }

    [Fact]
    public void TakingControlOfAPermanentIsNoEntry()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var theirs = (Permanent)game.Place(game.Bob, "Memnite");
        Arrive(game, game.Alice);
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));

        Celebrating(mice).Should().BeFalse("control of it changed; it did not enter (CR 110.2)");
    }

    [Theory]
    [InlineData("Dryad Arbor")]
    [InlineData("Seat of the Synod")]
    public void ALandOfAnyOtherTypeIsNotCounted(string land)
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        Arrive(game, game.Alice, land);
        Arrive(game, game.Alice);

        Celebrating(mice).Should().BeFalse("it entered as a land (CR 205.1)");
    }

    [Fact]
    public void ALandPutOntoTheBattlefieldFaceDownCounts()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        using (game.Game.EnterScope()) ManifestEffect.ManifestCard(game.Alice, forest, game.Services.Zones);
        Arrive(game, game.Alice);

        Celebrating(mice).Should().BeTrue("a face-down permanent is a creature and no land (CR 708.2a)");
    }

    [Fact]
    public void ACreatureAnEffectAlreadyMakesALandIsNotCounted()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var roots = (Permanent)game.Place(game.Alice, "Fountain of Youth");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Land]))), Layer.Type, roots));

        Arrive(game, game.Alice);
        Arrive(game, game.Alice);

        Celebrating(mice).Should().BeFalse("both entered as lands (CR 613.1d)");
    }

    [Fact]
    public async Task ACopyEnteringCountsOnce()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        var memnite = (Permanent)game.Place(game.Bob, "Memnite");
        game.Script(game.Alice).QueueFromPile(memnite);
        game.Script(game.Alice).QueueYesNo(true);
        await game.EnterAsync(game.Alice, "Clone");

        Celebrating(mice).Should().BeFalse("one entry");
        Arrive(game, game.Alice);
        Celebrating(mice).Should().BeTrue("the copy entered too");
    }

    [Fact]
    public async Task TheNextTurnStartsAtZeroForEachPlayer()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(Seat(), Seat());
        var mine = Mice(game, game.Alice);
        var theirs = Mice(game, game.Bob);
        Watcher(game, game.Alice, new TriggerDef.YourStep(Core.StateMachine.StepStateType.Upkeep));
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            Arrive(game, player);
            Arrive(game, player);
        }

        await game.ResolveAsync();
        Celebrating(mine).Should().BeTrue();
        Celebrating(theirs).Should().BeTrue();

        // An extra turn of the same player counts as its own turn (CR 500.7).
        var hand = game.Alice.Zones.Hand.Count;
        await game.RunTurnAsync(game.Alice, turn: 2);

        Celebrating(mine).Should().BeFalse("a new turn (CR 500.1)");
        Celebrating(theirs).Should().BeFalse("for every player");
        game.Alice.Zones.Hand.Count.Should().Be(hand + 1, "the draw of the turn and nothing from the upkeep trigger");
    }

    // CR 732.1: what an action that is returned had counted is counted no longer.
    [Fact]
    public void ReturningTheGameToAnEarlierPointTakesTheCountBack()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        Arrive(game, game.Alice);
        using var scope = game.Game.EnterScope();
        var back = game.Services.TurnState.RememberForReversal();
        Arrive(game, game.Alice);
        Celebrating(mice).Should().BeTrue();

        back();

        Celebrating(mice).Should().BeFalse("the second entry is no longer counted");
    }

    [Fact]
    public void APlayerWhoLeavesTakesNothingFromTheOthers()
    {
        using var game = new TestGame(new(), new(), new(), dave: new());
        var mine = Mice(game, game.Alice);
        var theirs = Mice(game, game.Bob);
        foreach (var player in new[] { game.Alice, game.Bob, game.Carol })
        {
            Arrive(game, player);
            Arrive(game, player);
        }

        using (game.Game.EnterScope()) game.Game.Leave(game.Carol, LeaveReason.Conceded);

        Celebrating(mine).Should().BeTrue();
        Celebrating(theirs).Should().BeTrue();
        game.Services.TurnState.NonlandEntriesOf(game.Players[3]).Should().Be(0);
    }

    [Fact]
    public void AForkKeepsItsOwnCount()
    {
        using var game = new TestGame();
        var mice = Mice(game, game.Alice);
        Arrive(game, game.Alice);
        var second = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        using var scope = game.Game.EnterScope();

        var fork = Core.Simulation.GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var other = fork.Players[0].Game!;
        var copy = (Permanent)fork.CardMap[mice.InstanceId];
        Celebrating(copy).Should().BeFalse("one entry carried over");
        using (other.EnterScope())
        {
            other.Services.Zones.MoveCard(fork.CardMap[second.InstanceId], ZoneType.Hand, ZoneType.Battlefield, fork.Players[0]);
            Celebrating(copy).Should().BeTrue("the second entry is the fork's");
        }

        Celebrating(mice).Should().BeFalse("and not the game's");
    }

    [Fact]
    public async Task ASavedGameReplaysWithTheCount()
    {
        const int seed = 4128;
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var casts = 0;
        PromptDto prompt;
        while (true)
        {
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var memnite = game.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Memnite");
            if (prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)) && memnite is not null && game.LiveStack.Count == 0)
            {
                casts++;
                await Submit(game, prompt, new CastSpellCommand(memnite.InstanceId, [], null, null));
                continue;
            }
            if (casts == 2 && game.LiveStack.Count == 0 && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }

        StaticBonusProof.Stats(Of(game)).Should().Be((3, 3));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        StaticBonusProof.Stats(Of(replay)).Should().Be((3, 3), "the replay made the same entries");

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: ["Memnite", "Memnite"], Battlefield: ["Armory Mice"]), new Seat()).Facade;
        }

        static Permanent Of(GameFacade facade) =>
            (Permanent)facade.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Armory Mice");

        static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
            facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    // The count is refreshed once for an event, and a board without such a condition only counts.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHundredTokensEnteringAtOnceAreAHundredEntries(bool withCondition)
    {
        using var game = new TestGame();
        var mice = withCondition ? Mice(game, game.Alice) : null;
        var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), chosenTargets: null);
        using var scope = game.Game.EnterScope();

        var before = GC.GetAllocatedBytesForCurrentThread();
        await TokenFactory.CreateOnBattlefieldAsync(
            new TokenFactory.TokenSpec("Fixture Token", 1, 1), game.Alice, 100, context);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Console.WriteLine($"100 tokens, condition on the board: {withCondition}, allocated {allocated} bytes");
        game.Services.TurnState.NonlandEntriesOf(game.Alice).Should().Be(100);
        if (mice is not null) Celebrating(mice).Should().BeTrue();
    }
}
