using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Random;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using EngineGame = Majik.Core.Game.Game;

namespace Majik.Core.Tests.Simulation;

public sealed class TriggeredModeTurnHistoryTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(64)]
    public async Task SimultaneousEntriesUseEachModeAndAskOnlyWhileOneIsAvailable(int entries)
    {
        using var game = NewGame();
        PlaceSource(game);
        var log = new DecisionLog();
        log.Attach(game.Game);
        EnterCreatures(game.Game, game.Alice, entries);
        game.Services.Triggers.PendingCount.Should().Be(entries);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        var asked = game.Services.Decisions.Asked;

        await Announce(game);

        // One order decision and two mode decisions, even when many more firings wait.
        (game.Services.Decisions.Asked - asked).Should().Be(3);
        Modes(game.Game).Should().Equal(0, 1);
        var questions = log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>().ToArray();
        questions.Should().HaveCount(2);
        questions[0].Unavailable.Should().OnlyContain(reason => reason == null);
        questions[1].Unavailable![0].Should().NotBeNull();
        questions[1].Unavailable![1].Should().BeNull();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(23);
        game.Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task CounteringTheFirstFiringDoesNotRefundItsModeAndTheNextTurnStartsFresh()
    {
        using var game = NewGame();
        PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0);

        game.AddMana(game.Bob, "1U");
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);

        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(1);
        await game.ResolveAsync();
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        game.Services.Stack.IsEmpty.Should().BeTrue();

        await game.RunTurnAsync(game.Bob, turn: game.Game.TurnNumber + 1);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModeChosenAfterPaymentReversalCountsForLaterFirings(bool sacrificeSource)
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        var sacrifice = sacrificeSource ? source : (Permanent)game.Place(game.Alice, "Grizzly Bears");
        EnterCreatures(game.Game, game.Alice, 1);
        await ReversePayment(game, sacrifice);

        await Announce(game);
        Modes(game.Game).Should().Equal(0);
        await game.ResolveAsync();

        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);

        Modes(game.Game).Should().Equal(1);
    }

    [Fact]
    public async Task WaitingFiringsOnEitherSideOfPaymentReversalShareHistoryInLiveGameAndFork()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 1);
        await ReversePayment(game, source);
        EnterCreatures(game.Game, game.Alice, 1);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        await Announce(game);
        Modes(game.Game).Should().Equal(0, 1);
        await game.ResolveAsync();

        var alice = fork.State.PlayerFor(game.Alice);
        alice.LifeTotal.Should().Be(23).And.Be(game.Alice.LifeTotal);
        alice.Zones.Hand.Count.Should().Be(1).And.Be(game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task PaymentReversedDuringAnnouncementStillSpendsEachModeOnce()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 3);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        Task? reversal = null;

        game.Services.Decisions.Decided += ReverseOnFirstMode;
        await Announce(game);
        game.Services.Decisions.Decided -= ReverseOnFirstMode;
        reversal.Should().NotBeNull();
        await reversal!;

        Modes(game.Game).Should().Equal(0, 1);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0, 1);

        void ReverseOnFirstMode(DecisionLogEntry entry)
        {
            if (entry.Decision is not ChooseOption || reversal is not null) return;
            reversal = ReversePayment(game, source);
            reversal.IsCompleted.Should().BeTrue("the payment reverses before the mode announcement resumes");
        }
    }

    [Fact]
    public async Task PaymentReversalKeepsEarlierAndReturnedSourceIncarnationsSeparate()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 2);
        var departed = source.Ref;
        game.Leave(source, ZoneType.Exile);
        await game.EnterAsync(game.Alice, source);
        source.Ref.Should().NotBe(departed);
        EnterCreatures(game.Game, game.Alice, 1);

        await ReversePayment(game, source);
        EnterCreatures(game.Game, game.Alice, 2);
        await Announce(game);

        Modes(game.Game).Should().Equal(0, 1, 0, 1);
        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
        firings.Count(firing => firing.SourceObject == departed).Should().Be(2);
        firings.Count(firing => firing.SourceObject == source.Ref).Should().Be(2);
    }

    private static async Task ReversePayment(TestGame game, Permanent sacrifice)
    {
        using var scope = game.Game.EnterScope();
        sacrifice.ClearSummoningSickness();
        var original = sacrifice.Ref;
        var context = PaymentContext.For(game.Alice);
        var cost = TotalCost.Of([new SacrificeSelfCost(sacrifice), AdditionalCost.Tap(sacrifice)],
            game.Alice, ManaSpendContext.None);
        var plan = Payment.Propose(cost, context);
        plan.Should().NotBeNull();

        await Assert.ThrowsAsync<InvalidPlayerActionException>(() =>
            Payment.ExecuteAsync(cost, plan!, context, game.Context()).AsTask());

        sacrifice.Zone.Should().Be(ZoneType.Battlefield);
        sacrifice.Ref.Should().Be(original);
        sacrifice.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task LosingTheAbilityDoesNotEraseItsWaitingFiringOrTurnHistory()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 1);
        var removal = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(removal);
        EnterCreatures(game.Game, game.Alice, 1);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0);
        await game.ResolveAsync();

        game.Services.Effects.Unregister(removal);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(1);
    }

    [Fact]
    public async Task EarlierAndLaterControllersShareHistoryWhileTheirFiringsKeepTheirControllers()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 1);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        EnterCreatures(game.Game, game.Bob, 2);

        await Announce(game);

        Modes(game.Game).Should().Equal(0, 1);
        game.Services.Stack.GetAll().Select(entry => entry.Controller).Should().Equal(game.Alice, game.Bob);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(23);
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAcceptedChoiceUsesNothingWhenItsAnnouncementIsCanceledOrTheControllerLeaves(bool concede)
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        if (concede) game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        EnterCreatures(game.Game, source.Controller!, 1);
        game.Script(source.Controller!).QueueMode(0);
        using var stop = new CancellationTokenSource();
        game.Services.Decisions.Decided += OnAnswer;
        if (concede) await Announce(game);
        else await FluentActions.Awaiting(() => Announce(game, stop.Token)).Should().ThrowAsync<OperationCanceledException>();

        game.Services.Decisions.Decided -= OnAnswer;
        game.Services.Stack.IsEmpty.Should().BeTrue();
        source.Controller.Should().BeSameAs(game.Alice);
        var ledger = source.TurnLedger;
        ledger.TurnUses.Should().BeNull();

        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0);

        void OnAnswer(DecisionLogEntry answer)
        {
            if (answer.Decision is not ChooseOption) return;
            if (concede) game.Game.Leave(game.Bob, LeaveReason.Conceded);
            else stop.Cancel();
        }
    }

    [Fact]
    public async Task TargetLegalityAndHistoryBothConstrainTheOffer()
    {
        using var game = NewGame();
        var artifact = TargetSpec.Artifact();
        PlaceSource(game, Frame(new ModeDef("Destroy target artifact.", Seq.Of(artifact),
            new EffectDef.Destroy(new Affected.Target(0)))));
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueMode(0);
        EnterCreatures(game.Game, game.Alice, 2);

        await Announce(game);

        Modes(game.Game).Should().Equal(0);
        log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>().Should()
            .ContainSingle().Which.Unavailable![1].Should().StartWith("No legal target");
        var ring = game.Place(game.Bob, "Sol Ring");
        game.Script(game.Alice).QueueTargets([ring]);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        Modes(game.Game).Should().Equal(0, 1);
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);

        game.Place(game.Bob, "Sol Ring");
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ANewPermanentCopyHasItsOwnHistoryAndAStackCopyKeepsItsChoice()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();

        var copiedEntry = OntoTheStack.CopyTriggeredMode(stack, original, game.Carol, game.Services.EventBus);
        Modes(game.Game).Should().Equal(0, 0);
        copiedEntry.Controller.Should().BeSameAs(game.Carol);
        copiedEntry.SourceObjectOf(copiedEntry.Id).Should().Be(source.Ref);
        source.TurnLedger.TurnUses!.Values.Select(use => use.Times).Should().Equal(1);

        var copy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, source, expiresAtEndOfTurn: true);
        EnterCreatures(game.Game, game.Alice, 1);
        await Announce(game);
        var modes = stack.TargetableEntries().Cast<StackEntry>()
            .Select(entry => ((TriggeredAbility)entry.Object, entry.Id)).Skip(2)
            .Select(entry => (entry.Item1.SourceObjectOf(entry.Id), entry.Item1.ModeOfEntry(entry.Id)!.Value.Choice.Single()));
        modes.Should().BeEquivalentTo([(source.Ref, 1), (copy.Ref, 0)]);
    }

    [Fact]
    public async Task TwoOccurrencesOfTheSamePrintedFrameEachGetTheirOwnModeHistory()
    {
        using var game = NewGame();
        var frame = Frame();
        PlaceSource(game, frame, frame);
        EnterCreatures(game.Game, game.Alice, 3);

        await Announce(game);

        Modes(game.Game).Should().Equal(0, 0, 1, 1);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(26);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksShareWaitingHistoryWithinEachIncarnationAndAreIsolatedFromEachOther(bool blink)
    {
        using var live = NewGame();
        var source = PlaceSource(live);
        EnterCreatures(live.Game, live.Alice, 1);
        await Announce(live);
        var old = source.Ref;
        EnterCreatures(live.Game, live.Alice, 2);
        if (blink)
        {
            live.Leave(source, ZoneType.Exile);
            await live.EnterAsync(live.Alice, source);
            EnterCreatures(live.Game, live.Alice, 2);
        }

        foreach (var supplied in new[] { false, true })
        {
            var fork = SandboxGame.From(live.Players, new GameRandom(1), _ =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                agent.QueueMode(1);
                if (blink)
                {
                    agent.QueueMode(0);
                    agent.QueueMode(1);
                }
                return agent;
            }, supplied ? live.Services.Stack : null, live.Services.TurnState, live.Services.Cards);
            fork.State.IsComplete.Should().BeTrue();
            var player = fork.Game.Players[0];
            var log = new DecisionLog();
            log.Attach(fork.Game);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

            log.Entries.Where(entry => entry.Decision is ChooseOption)
                .Select(entry => ((IReadOnlyList<int>)entry.Answer!).Single())
                .Should().Equal(blink ? [1, 0, 1] : [1]);
            player.LifeTotal.Should().Be(blink ? 26 : 23);
            player.Zones.Hand.Count.Should().Be(blink ? 2 : 1);
            EnterCreatures(fork.Game, player, 1);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            log.Entries.Count(entry => entry.Decision is ChooseOption).Should().Be(blink ? 3 : 1);
            Modes(live.Game).Should().Equal(0);
            live.Alice.LifeTotal.Should().Be(20);
        }

        await Announce(live);
        Modes(live.Game).Should().Equal(blink ? [0, 1, 0, 1] : [0, 1]);
        live.Services.Stack.GetAll().OfType<TriggeredAbility>().Take(2)
            .Should().OnlyContain(firing => firing.SourceObject == old);
    }

    private static TestGame NewGame() =>
        new(new(Deck: ["Forest", "Forest"]), new(Deck: ["Island", "Island"]), carol: new(Deck: ["Swamp"]));

    private static TriggeredAbilityDef Frame(ModeDef? secondMode = null) => new(
        new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true),
        new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            secondMode ?? new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1))))))
        { EachModeOncePerTurn = true };

    private static Permanent PlaceSource(TestGame game, params TriggeredAbilityDef[] frames)
    {
        var definition = CardDefinition.Creature("Fixture Mode History", "{1}", 2, 2);
        if (frames.Length == 0) definition.WithAbility(Frame());
        foreach (var frame in frames) definition.WithAbility(frame);
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    private static void EnterCreatures(EngineGame game, Player player, int count)
    {
        using var scope = game.EnterScope();
        var moves = new ZoneMove[count];
        for (var i = 0; i < moves.Length; i++)
        {
            var creature = game.Place(player, game.CreateCard(player, "Grizzly Bears"), ZoneType.Hand);
            moves[i] = new ZoneMove(creature, ZoneType.Battlefield, player);
        }
        game.Services.Zones.MoveCardsTo(moves);
    }

    private static async Task Announce(TestGame game, CancellationToken ct = default)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context(), ct);
    }

    private static int[] Modes(EngineGame game) => game.Services.Stack.GetAll().Cast<TriggeredAbility>()
        .Zip(game.Services.Stack.GetEntryIds(), (trigger, id) => trigger.ModeOfEntry(id)!.Value.Choice.Single()).ToArray();
}
