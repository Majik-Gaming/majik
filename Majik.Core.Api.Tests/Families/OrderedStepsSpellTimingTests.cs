using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What happens to a spell of several instructions when its targets, its controller or the game change under it: an
/// illegal target takes only its own instruction with it while another target is legal (CR 608.2b), a player who left
/// does nothing more (CR 800.4a), and a fork or a restored game finishes the same instructions.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class OrderedStepsSpellTimingTests
{
    private const string Whisper = "Night's Whisper";
    private const string Imp = "Stinkweed Imp";

    // No playable card prints two targets or "each opponent" in such a line, so these words are given to the reader.
    private const string TwoTargets = "target player loses 1 life, target opponent loses 2 life, and you gain 3 life";
    private const string Drain = "each opponent loses 1 life and you gain 1 life";

    private static CardDefinition Printing(string words)
    {
        var session = Grammar.Engine.Start();
        var steps = OrderedSteps.Read(new Phrase(words), session);
        if (steps is null)
        {
            // A counter step is read by the family's own step reader, in a session with nothing left of the first try.
            session = Grammar.Engine.Start();
            // A family's claim is read for a card. A drain names its spell, whose capital the split lowered.
            var drain = System.Text.RegularExpressions.Regex.Match(words, @"\A(?<self>[^.]+?) deals \d+ damage to each opponent and you gain ");
            var name = drain.Success ? SliceInfo.Sentence(drain.Groups["self"].Value) : "Fixture";
            var face = new Majik.Core.CardData.CardEntity { Name = name, TypeLine = "Instant", ManaCost = "{0}", OracleText = words };
            steps = OrderedSteps.Read(new Phrase(words) with { Card = face }, session, new SpellStepReader(name, session.Targets));
            Assert.True(steps is not null, $"The ordered spell fixture could not read '{words}'.");
        }

        return CardDefinition.Instant("Fixture", "{0}").Spell(targets =>
        {
            foreach (var target in session.Targets) targets.Target(target);
        }, steps).Build();
    }

    [Theory]
    [InlineData("Bob", "life Carol -2|life Alice +3")]
    [InlineData("Carol", "life Bob -1|life Alice +3")]
    [InlineData("both", "")]
    public async Task AnIllegalTarget_TakesOnlyItsOwnInstruction_AndAllIllegalTakesAll(string hexproof, string expected)
    {
        using var game = NewGame(3);
        var card = Built(game, TwoTargets);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        if (hexproof != "Carol") game.Place(game.Bob, "Leyline of Sanctity");
        if (hexproof != "Bob") game.Place(game.Carol, "Leyline of Sanctity");
        var events = Watch(game);
        await game.ResolveAsync();

        events.Should().Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries));
    }

    // CR 101.4, 800.4a: every opponent still in the game, and the controller gains once.
    [Fact]
    public async Task EachOpponent_LosesLife_AndThoseWhoLeftDoNot()
    {
        using var game = NewGame(4);
        var card = Built(game, Drain);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        game.Carol.LoseLife(20);
        game.CheckStateBasedActions();
        var events = Watch(game);
        await game.ResolveAsync();

        events.Should().Equal("life Bob -1", "life Dave -1", "life Alice +1");
    }

    // CR 101.4: in turn order from the active player, not from the spell's controller.
    [Fact]
    public async Task EachOpponent_LosesLife_InTurnOrderFromTheActivePlayer()
    {
        using var game = NewGame(4);
        game.SetTurn(game.Carol);
        var card = Built(game, Drain);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        var events = Watch(game);
        await game.ResolveAsync();

        events.Should().Equal("life Carol -1", "life Dave -1", "life Bob -1", "life Alice +1");
    }

    // A copy made while the first step waits for an answer shares nothing with the live spell, which finishes its steps.
    [Fact]
    public async Task AForkAtAChoiceInsideTheFirstStep_ChangesNothingInTheGame_WhichFinishesTheSteps()
    {
        using var game = NewGame(3);
        game.Place(game.Alice, Imp, ZoneType.Graveyard);
        var card = (Card)game.Place(game.Alice, Whisper, ZoneType.Hand);
        game.AddMana(game.Alice, "BB");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        var agent = new Waiting();
        game.SetAgent(game.Alice, agent);
        var resolving = game.ResolveAsync();
        (await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound)).Should().BeSameAs(agent.Asked.Task);

        var before = Print(game);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Print(game).Should().Be(before);

        agent.Answer.TrySetResult(false);
        await resolving.WaitAsync(HangGuard.Bound);
        game.Alice.LifeTotal.Should().Be(18);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);

        static string Print(TestGame game) =>
            StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    private sealed class Waiting : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    // A fork with the spell on the stack, and a fork of that fork, finish every step for themselves.
    [Fact]
    public async Task AForkAndAForkOfTheFork_FinishEveryStep_AndLeaveTheGameAlone()
    {
        using var game = NewGame();
        var card = (Card)game.Place(game.Alice, Whisper, ZoneType.Hand);
        game.AddMana(game.Alice, "BB");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, []))).Should().BeTrue();

        var first = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var second = SandboxGame.From(first.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (second.Driver.Open()) await second.Driver.PriorityRoundAsync();
        using (first.Driver.Open()) await first.Driver.PriorityRoundAsync();

        var inFirst = first.State.PlayerFor(game.Alice);
        foreach (var alice in new[] { inFirst, second.State.PlayerFor(inFirst) })
        {
            alice.LifeTotal.Should().Be(18);
            alice.Zones.Hand.GetCards().Should().HaveCount(2);
        }

        game.Alice.LifeTotal.Should().Be(20, "the live game is unchanged");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();

        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(18);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);
    }

    // A save taken at the dredge question inside the first step restores to the same end of the spell.
    [Fact]
    public async Task ASaveWithAChoicePendingInsideTheFirstStep_ReplaysTheRestOfTheSteps()
    {
        const int seed = 350919663;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Whisper], Battlefield: ["Swamp", "Swamp"], Graveyard: [Imp]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.GetCards().Single(card => card.Name == Whisper);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Next(prompts.Reader);
            while (prompt.YesNoView?.SourceCardName != Imp)
            {
                GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : prompt.YesNoView is not null ? new ChooseYesNoCommand(false)
                    : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                        ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(prompts.Reader);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var actual = await Finish(live, prompts.Reader, prompt);

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Next(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            replayPrompt.YesNoView!.SourceCardName.Should().Be(Imp);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            // The spell is off the stack while it resolves, so the next priority prompt is its end.
            while (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                GameCommand command = new ChooseYesNoCommand(false);
                await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(reader);
            }

            facade.Alice.LifeTotal.Should().Be(18);
            facade.Alice.Zones.Hand.GetCards().Should().HaveCount(9, "seven cards were drawn to open and two by the spell");
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    // CR 800.4a: the spell's controller concedes at the dredge question; the later steps do nothing.
    [Fact]
    public async Task AConcessionInsideTheFirstStep_EndsTheSpell_AndTheGameGoesOn()
    {
        var table = LiveTable.Create(new Seat(Hand: [Whisper], Battlefield: ["Swamp", "Swamp"], Graveyard: [Imp]),
            new Seat(), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Whisper);
        var changes = new List<LifeChangedEvent>();
        var drawn = new List<CardDrawnEvent>();
        live.EventBus.Subscribe<LifeChangedEvent>(changes.Add);
        live.EventBus.Subscribe<CardDrawnEvent>(drawn.Add);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (concession is not null || p.YesNoView?.SourceCardName != Imp) return;
            retired = p;
            concession = live.ConcedeAsync(table.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        await concession!.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        changes.Should().BeEmpty();
        drawn.Should().BeEmpty();
        live.LiveStack.IsEmpty.Should().BeTrue();
        table.Bob.HasLost.Should().BeFalse();
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    internal static Card Built(TestGame game, string words) =>
        game.Place(game.Alice, (Card)DefinitionBuild.Build(Printing(words), game.Alice), ZoneType.Hand);

    private static List<string> Watch(TestGame game)
    {
        var events = new List<string>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(e => events.Add($"life {e.Player.Name} {e.NewLife - e.PreviousLife:+0;-0}"));
        return events;
    }
}
