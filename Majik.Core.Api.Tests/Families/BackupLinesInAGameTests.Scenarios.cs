using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BackupLinesInAGameTests
{
    // ── Putting the ability on the stack (CR 603.3) ─────────────────────

    [Fact]
    public async Task WithNoCreatureToTarget_TheAbilityIsRemoved()
    {
        using var game = NewGame();
        var placed = game.Record<CounterAddedEvent>();
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        ScenarioKit.Leave(game, bearer);

        await game.ResolveAsync();

        placed.Should().BeEmpty("no creature is left to target (CR 603.3d)");
        game.Services.Stack.Count.Should().Be(0);
    }

    /// <summary>CR 101.4, 603.3b, 702.165d: two that enter at once each back the other up, and each gives only
    /// what its own card prints.</summary>
    [Fact]
    public async Task TwoEnteringAtOnce_BackEachOtherUp_InApnapOrder()
    {
        using var game = new TestGame();
        var plane = (Permanent)game.Place(game.Alice, Aeronaut, ZoneType.Hand);
        var knight = (Permanent)game.Place(game.Bob, Sentinel, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([knight]);
        game.Script(game.Bob).QueueTargets([plane]);
        var added = game.Record<StackObjectAddedEvent>();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(knight, ZoneType.Battlefield, game.Bob), new(plane, ZoneType.Battlefield, game.Alice)]);

        await game.ResolveAsync();

        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Source).Should().Equal(plane, knight);
        Plus(plane).Should().Be(1);
        Plus(knight).Should().Be(1);
        KeywordsOf(plane).Should().Equal("Flying", "Vigilance");
        KeywordsOf(knight).Should().Equal("Flying", "Vigilance");
    }

    /// <summary>CR 702.165a, 113.2c: each instance is its own triggered ability with its own target. No card of
    /// the supported ten prints more than one, so this one is made up.</summary>
    [Fact]
    public async Task EachInstanceTriggersSeparately_WithItsOwnTarget()
    {
        using var game = NewGame();
        var bears = Other(game, game.Alice, Bears);
        var giant = Other(game, game.Alice, "Hill Giant");
        var entity = new CardEntity
        {
            Name = "Triple Backup Fixture", TypeLine = "Creature — Elemental", ManaCost = "{3}",
            Power = "2", Toughness = "2", OracleText = "Backup 1, backup 1, backup 1\nTrample",
        };
        var factory = new ScryfallCardFactory(new EmbeddedCardRepository(() => [entity]), game.Services.Replacements,
            game.Services.Effects, game.Services.Triggers, game.Services.EventBus, game.Services.Zones);
        var bearer = (Permanent)factory.Create(entity.Name, game.Alice);
        foreach (var target in new[] { bears, giant, bearer }) game.Script(game.Alice).QueueTargets([target]);
        game.Enter(game.Alice, (Card)bearer);
        var stacked = 0;
        AtPriority(game, () => stacked = game.Services.Stack.Count);

        await game.ResolveAsync();

        stacked.Should().Be(3);
        new[] { Plus(bears), Plus(giant), Plus(bearer) }.Should().Equal(1, 1, 1);
        KeywordsOf(bears).Should().Equal("Trample");
        KeywordsOf(giant).Should().Equal("Trample");
    }

    [Fact]
    public async Task OnlyThePrintedFlyingBelowBackupIsGrantedBesideAQuotedCopy()
    {
        using var game = NewGame();
        var bears = Other(game, game.Alice, Bears);
        var row = new CardEntity
        {
            Name = "Backup Quotation Fixture", TypeLine = "Creature — Elemental", ManaCost = "{3}",
            Power = "2", Toughness = "2", OracleText = "Other Dragons you control have “Haste\nFlying\nVigilance.”\nBackup 1\nFlying",
        };
        var factory = new ScryfallCardFactory(new EmbeddedCardRepository(() => [row]), game.Services.Replacements,
            game.Services.Effects, game.Services.Triggers, game.Services.EventBus, game.Services.Zones);
        var bearer = (Permanent)factory.Create(row.Name, game.Alice);
        game.Script(game.Alice).QueueTargets([bears]);
        var added = game.Record<StackObjectAddedEvent>();
        game.Enter(game.Alice, (Card)bearer);

        await game.ResolveAsync();

        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Source).Should().Equal(bearer);
        Plus(bears).Should().Be(1);
        Plus(bearer).Should().Be(0);
        KeywordsOf(bears).Should().Equal("Flying");
        Majik.Core.Combat.CombatAbilities.HasKeyword(bears, "Haste").Should().BeFalse();
    }

    [Fact]
    public async Task CounteringTheAbility_GivesNeitherCountersNorAbilities()
    {
        using var game = new TestGame();
        var bears = Other(game, game.Alice, Bears);
        game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();

        Plus(bears).Should().Be(0);
        KeywordsOf(bears).Should().BeEmpty();
    }

    // ── The target as the ability resolves (CR 608.2b) ──────────────────

    [Theory]
    [InlineData("blinks")]
    [InlineData("gains hexproof")]
    [InlineData("stops being a creature")]
    public async Task AnIllegalTarget_GetsNothing(string change)
    {
        using var game = new TestGame();
        var bears = Other(game, game.Bob, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        if (change == "blinks")
            using (game.Game.EnterScope())
            {
                game.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Exile);
                game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield);
            }
        else if (change == "gains hexproof")
            await ScenarioKit.Cast(game, game.Bob, "Blossoming Defense", "G", bears);
        else
            game.Services.Effects.Register(TypeEffects.NotACreature(bears));
        await game.ResolveAsync();

        Plus(bears).Should().Be(0);
        Plus(bearer).Should().Be(0);
        KeywordsOf(bears).Should().NotContain("Flying");
    }

    [Fact]
    public async Task ATargetThatChangesController_StillGetsBoth()
    {
        using var game = new TestGame();
        var bears = Other(game, game.Alice, Bears);
        game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        bears.ChangeController(game.Bob);
        await game.ResolveAsync();

        Plus(bears).Should().Be(1);
        KeywordsOf(bears).Should().Equal("Flying");
    }

    [Fact]
    public async Task ATargetWhoseOwnerConcedes_LeavesWithThem()
    {
        using var game = new TestGame(carol: new TestSeat());
        var bears = Other(game, game.Carol, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();

        game.Carol.HasLost.Should().BeTrue();
        Plus(bears).Should().Be(0);
        Plus(bearer).Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
    }

    // ── The source as the ability resolves (CR 113.7a, 702.165c-d) ──────

    [Theory]
    [InlineData("dies")]
    [InlineData("returns to hand")]
    [InlineData("changes controller")]
    [InlineData("loses its abilities")]
    public async Task WhatHappensToTheSourceInResponse_ChangesNothing(string change)
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Island"]));
        var bears = Other(game, game.Alice, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        if (change == "dies") ScenarioKit.Leave(game, bearer);
        else if (change == "returns to hand") ScenarioKit.Leave(game, bearer, ZoneType.Hand);
        else if (change == "changes controller") bearer.ChangeController(game.Bob);
        else await ScenarioKit.Cast(game, game.Bob, "Dress Down", "1U");
        await game.ResolveAsync();

        Plus(bears).Should().Be(1);
        KeywordsOf(bears).Should().Equal(["Flying"], "a gain newer than a loss of all abilities stands (CR 613.7)");
    }

    /// <summary>CR 400.7, 702.165a: a return before targets are chosen makes the same card another creature.
    /// Dress Down suppresses the second entry and makes the grant from the first one visible.</summary>
    [Fact]
    public async Task TheFirstEntryCanGrantFlyingToTheReturnedSource()
    {
        using var game = NewGame();
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        ScenarioKit.Leave(game, bearer, ZoneType.Exile);
        game.Enter(game.Bob, "Dress Down");
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield);
        KeywordsOf(bearer).Should().BeEmpty();
        game.Script(game.Alice).QueueTargets([bearer]);
        await game.ResolveAsync();
        Plus(bearer).Should().Be(1);
        KeywordsOf(bearer).Should().Equal("Flying");
    }

    /// <summary>CR 702.165a: only "another" creature gains them. A source that backed itself up and lost its
    /// abilities in response has none afterwards.</summary>
    [Fact]
    public async Task ASourceBackingItselfUp_DoesNotRegainWhatItLost()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Island"]));
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bearer]);
        await StackPending(game);

        await ScenarioKit.Cast(game, game.Bob, "Dress Down", "1U");
        await game.ResolveAsync();

        Plus(bearer).Should().Be(1);
        KeywordsOf(bearer).Should().BeEmpty();
    }

    [Fact]
    public async Task AnAbilityTheSourceGainsInResponse_IsNotGranted()
    {
        using var game = new TestGame();
        var bears = Other(game, game.Alice, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);

        await ScenarioKit.Cast(game, game.Alice, "Temur Battle Rage", "1R", bearer);
        await game.ResolveAsync();

        KeywordsOf(bearer).Should().Contain("Double strike");
        KeywordsOf(bears).Should().Equal(["Flying"], "the abilities are those printed below the line (CR 702.165d)");
    }

    [Fact]
    public async Task AnEntryUnderALossOfAllAbilities_TriggersNothing()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Island"]));
        game.Enter(game.Bob, "Dress Down");
        await game.ResolveAsync();
        var bears = Other(game, game.Alice, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, Aeronaut);

        await game.ResolveAsync();

        Plus(bears).Should().Be(0);
        Plus(bearer).Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
    }

    [Fact]
    public async Task ALaterLossOfAllAbilities_TakesTheGrantedOne()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Island", "Island"]));
        var bears = BackUp(game, Aeronaut);
        await game.ResolveAsync();
        KeywordsOf(bears).Should().Equal("Flying");

        game.Enter(game.Bob, "Dress Down");
        await game.ResolveAsync();

        KeywordsOf(bears).Should().BeEmpty();
        Plus(bears).Should().Be(1);
    }

    // ── Copies (CR 707.2) ───────────────────────────────────────────────

    [Fact]
    public async Task ACloneHasItsOwnBackup_AndMayBackUpTheCardItCopied()
    {
        using var game = new TestGame();
        var knight = (Permanent)game.Place(game.Alice, Sentinel);
        game.Script(game.Alice).QueueFromPile(knight);
        game.Script(game.Alice).QueueTargets([knight]);

        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        clone.GetEffectiveName().Should().Be(Sentinel);
        Plus(knight).Should().Be(1);
        Plus(clone).Should().Be(0);
    }

    [Fact]
    public async Task ATokenCopyOfACardBuiltFromItsText_HasItsOwnBackup()
    {
        using var game = new TestGame();
        var mauler = (Permanent)game.Place(game.Bob, Mauler);
        var bears = Other(game, game.Alice, Bears);
        await ScenarioKit.Cast(game, game.Alice, "Rite of Replication", "2UU", mauler);
        // Queued after the cast, so the spell's own target does not take it.
        game.Script(game.Alice).QueueTargets([bears]);
        await game.ResolveAsync();

        Plus(bears).Should().Be(2);
        KeywordsOf(bears).Should().Equal("Menace");
    }

    // ── Replacement effects on the counters (CR 614, 122.6) ─────────────

    [Theory]
    [InlineData("Doubling Season", 2)]
    [InlineData("Solemnity", 0)]
    public async Task ChangingTheCountersLeavesTheAbilitiesAlone(string replacement, int expected)
    {
        using var game = new TestGame();
        game.Place(game.Alice, replacement);
        var bears = BackUp(game, Aeronaut);
        var placed = game.Record<CounterAddedEvent>();

        await game.ResolveAsync();

        Plus(bears).Should().Be(expected);
        placed.Count.Should().Be(expected == 0 ? 0 : 1);
        KeywordsOf(bears).Should().Equal("Flying");
    }

    [Fact]
    public async Task EitherReplacementOrderResumesTheSameBackupOnce()
    {
        var outcomes = new List<int>();
        foreach (var pick in new[] { 0, 1 })
        {
            using var game = NewGame();
            game.Place(game.Alice, "Doubling Season");
            game.Place(game.Alice, "Hardened Scales");
            var bears = BackUp(game, Aeronaut);
            game.Script(game.Alice).QueueReplacementOrder(pick);
            var placed = game.Record<CounterAddedEvent>();
            await game.ResolveAsync();
            placed.Should().ContainSingle();
            KeywordsOf(bears).Should().Equal("Flying");
            outcomes.Add(Plus(bears));
        }
        outcomes.Order().Should().Equal(3, 4);
    }

    // ── The bot, forks and saves ────────────────────────────────────────

    [Fact]
    public async Task TheBotBacksUpACreatureOfItsOwn()
    {
        using var game = new TestGame();
        var mine = Other(game, game.Alice, Bears);
        var theirs = Other(game, game.Bob, "Hill Giant");
        var bearer = (Permanent)game.Enter(game.Alice, "Boon-Bringer Valkyrie");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 1)));

        await game.ResolveAsync();

        Plus(theirs).Should().Be(0);
        (Plus(mine) + Plus(bearer)).Should().Be(1);
    }

    [Fact]
    public async Task TwoGrantsToOneCreature_SurviveAFork_AndEndTogetherAtCleanup()
    {
        using var game = NewGame();
        var bears = BackUp(game, Aeronaut);
        await game.ResolveAsync();
        game.Enter(game.Alice, Sentinel);
        game.Script(game.Alice).QueueTargets([bears]);
        await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(89), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.State.CopyOf(bears);
        KeywordsOf(copy).Should().Equal("Flying", "Vigilance");
        Plus(copy).Should().Be(2);

        await game.BeginStepAsync(StepStateType.End);
        KeywordsOf(bears).Should().Equal("Flying", "Vigilance");
        await game.RunTurnAsync(game.Alice, turn: 2);
        KeywordsOf(bears).Should().BeEmpty();
        Plus(bears).Should().Be(2);
        KeywordsOf(copy).Should().Equal("Flying", "Vigilance");
    }

    [Fact]
    public async Task AForkOfTheStackedAbility_CanAnswerItDifferently()
    {
        using var game = new TestGame();
        var bears = Other(game, game.Alice, Bears);
        game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);
        await StackPending(game);
        var fork = SandboxGame.From(game.Players, new GameRandom(89), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var forkAlice = fork.State.PlayerFor(game.Alice);
        var forkBears = (Permanent)fork.State.CopyOf(bears);

        using (fork.Driver.Open())
        {
            fork.Game.Services.Zones.MoveCard(forkBears, ZoneType.Battlefield, ZoneType.Graveyard);
            fork.Driver.SetPosition(forkAlice, 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }
        await game.ResolveAsync();

        Plus(forkBears).Should().Be(0);
        fork.Game.Services.Stack.Count.Should().Be(0);
        Plus(bears).Should().Be(1);
        KeywordsOf(bears).Should().Equal("Flying");
    }

    [Fact]
    public async Task SavingAtTheTargetChoice_RestoresAndReplaysTheSameGame()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Aeronaut], Battlefield: ["Plains", "Plains", "Plains", "Plains", "Plains", Bears]),
            new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(89));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(89)).WaitAsync(HangGuard.Bound);
        var card = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == Aeronaut);
        var choosing = false;
        for (var i = 0; i < 64 && !choosing; i++)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) { choosing = true; break; }
            GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(true)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.ChoiceView is { } choice ? new ChoiceCommand(choice.Kind,
                    (prompt.ChoiceOptions?.Select(option => option.Id)
                        ?? prompt.Candidates?.Select(c => c.InstanceId) ?? []).Take(choice.Min).ToArray())
                : prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true ? LiveTable.Cast(card)
                : new PassPriorityCommand();
            await live.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        choosing.Should().BeTrue("the game asks for the backup target");
        var saved = live.SaveSnapshot();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(89));
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);

        await Finish(live);
        await Finish(replay);

        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true));

        static async Task Finish(GameFacade game)
        {
            var bears = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == Bears);
            await game.SubmitAsync(new ChooseTargetsCommand([bears.InstanceId]) { PlayerId = game.Alice.Id })
                .WaitAsync(HangGuard.Bound);
            foreach (var player in new[] { game.Alice, game.Bob })
                await game.SubmitAsync(new PassPriorityCommand { PlayerId = player.Id }).WaitAsync(HangGuard.Bound);
            Plus(bears).Should().Be(1);
            KeywordsOf(bears).Should().Equal("Flying");
        }
    }

    private static Task<bool> StackPending(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}
