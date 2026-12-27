using System.Text.Json;
using System.Threading.Channels;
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

public sealed partial class CasterAwareEntryInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkAndReplayKeepTheCasterOfAWaitingEntry(int seats)
    {
        const int seed = 352984695;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var hook = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Fixture);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var named = Assert.IsAssignableFrom<Permanent>(firing.Source);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atSave = Fingerprint(live);

        var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.LiveStack, live.Game.Services.TurnState, live.Game.Services.Cards);
        var forkedFiring = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        var forkedSource = (Permanent)fork.State.CardMap[named.InstanceId];
        Assert.Equal(firing.SourceObject, forkedFiring.SourceObject);
        Assert.Equal(live.Alice.Id, ObjectViews.CasterOf(forkedSource, forkedFiring.SourceObject));
        var hand = fork.State.PlayerFor(live.Alice).Zones.Hand.Count;
        using (fork.Driver.Open())
        {
            fork.Game.Services.Zones.MoveCardTo(forkedSource, ZoneType.Exile);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(hand + 1, fork.State.PlayerFor(live.Alice).Zones.Hand.Count);
        Assert.Equal(atSave, Fingerprint(live));

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seats),
            game => game.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(atSave, Fingerprint(replay));

        await Finish(live, prompts, prompt);
        await Finish(replay, replayPrompts, restored);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static async Task Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
    {
        var hand = game.Alice.Zones.Hand.Count;
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, queue, prompt, new PassPriorityCommand());
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
    }

    private static string Fingerprint(GameFacade game)
    {
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        var caster = ObjectViews.CasterOf(Assert.IsAssignableFrom<Permanent>(firing.Source), firing.SourceObject);
        Assert.Equal(game.Alice.Id, caster);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true)
            + $"|{firing.SourceObject}|{caster:N}";
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static GameFacade Position(int seats) =>
        LiveTable.CreateWithRepository(new WithCasterWitness(),
            [new Seat(Hand: [Fixture]), .. Enumerable.Repeat(new Seat(), seats - 1)]).Facade;

    private sealed class WithCasterWitness : ICardRepository
    {
        private static readonly CardEntity Row = new()
        {
            Name = Fixture, ManaCost = "{0}", TypeLine = "Creature — Bird", Power = "2", Toughness = "2",
            OracleText = $"{Head}, {Words}.", IsImplemented = true,
        };

        public CardEntity? GetByName(string name) => name == Fixture ? Row : EmbeddedCardRepository.Shared.GetByName(name);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) => [.. names.Select(GetByName).OfType<CardEntity>()];
        public bool IsImplemented(string name) => name == Fixture || EmbeddedCardRepository.Shared.IsImplemented(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            throw new NotSupportedException();
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }
}
