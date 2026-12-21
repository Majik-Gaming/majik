using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastManaValueBounceInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NestedForksKeepTheLimitAndChoiceAfterTheSpellAndSourceAreGone(bool stacked, bool choose)
    {
        using var live = new TestGame();
        var source = (Permanent)live.Place(live.Alice, Tyrant);
        var target = (Permanent)live.Place(live.Bob, "Hill Giant");
        var dearer = live.Place(live.Bob, "Air Elemental");
        Choose(live, live.Alice, choose ? target : null);
        await Cast(live, live.Alice, 2);
        using (live.Game.EnterScope())
        {
            Majik.Core.Primitives.Fx.Counter(live.Services.Stack,
                live.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single());
            live.Leave(source, ZoneType.Graveyard);
        }
        if (stacked) await Stack(live);

        var (first, firstAgent) = Fork(live.Game);
        var (second, secondAgent) = Fork(first.Game);
        foreach (var (copy, agent) in new[] { (first, firstAgent), (second, secondAgent) })
        {
            copy.State.IsComplete.Should().BeTrue();
            var copied = (Permanent)copy.Game.TryGet(target.Ref)!;
            var above = copy.Game.TryGet(dearer.Ref);
            agent.OtherTargets = request =>
            {
                request.LegalCandidates.Should().Equal(copied);
                return choose ? [copied] : [];
            };
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            copied.Zone.Should().Be(choose ? ZoneType.Hand : ZoneType.Battlefield);
            ((Permanent)above!).Zone.Should().Be(ZoneType.Battlefield);
        }
        target.Zone.Should().Be(ZoneType.Battlefield, "the live game is unchanged");
    }

    private static (SandboxGame Copy, ScriptedAgent Agent) Fork(Majik.Core.Game.Game game)
    {
        var agent = new ScriptedAgent { PlainAnswers = true };
        return (SandboxGame.From(game.Players, new GameRandom(1), _ => agent, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared), agent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayingThePromptOrTheStackedFiringReturnsTheSameTarget(bool stacked)
    {
        const int seed = 349697375;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var bolt = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Lightning Bolt");
        var ring = live.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == "Sol Ring").InstanceId;
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var pending = await Next(prompts);
        var cast = false;
        while (!(cast && pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
            && pending.Candidates!.Any(candidate => candidate.InstanceId == ring)))
        {
            GameCommand command;
            if (!cast && pending.LegalActions?.CastableCardIds.Contains(bolt.InstanceId) == true)
            {
                command = LiveTable.Cast(bolt);
                cast = true;
            }
            else
                command = cast && pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([live.Bob.Id])
                    : pending.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }
        pending.Candidates.Should().ContainSingle("Hill Giant costs more than the Bolt");
        if (stacked) pending = await Answer(live, prompts, pending, new ChooseTargetsCommand([ring]));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(pending.PlayerId);
        restored.ExpectedKinds.Should().Equal(pending.ExpectedKinds);
        (await Finish(replay, repeated, restored)).Should().Be(await Finish(live, prompts, pending));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            if (!stacked) prompt = await Answer(facade, queue, prompt, new ChooseTargetsCommand([ring]));
            Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
            while (facade.LiveStack.Count > 0) prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            facade.Bob.Zones.Hand.CardsView.Should().Contain(card => card.InstanceId == ring);
            facade.Bob.LifeTotal.Should().Be(17);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount,
                includeStackIdentity: true);
        }
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: ["Lightning Bolt"], Battlefield: [Tyrant, "Mountain"]),
        new Seat(Battlefield: ["Sol Ring", "Hill Giant"])).Facade;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt,
        GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
