using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class TriggeringObjectDamageInAGameTests
{
    [Theory]
    [InlineData(null, "Grizzly Bears", Damage)]
    [InlineData("Dragon Tempest", "Dragon Egg", 3)]
    [InlineData("Warstorm Surge", "Grizzly Bears", 2)]
    public async Task AReplayedPositionAndItsForkResolveEachEntryWithItsOwnDealer(string? enchantment, string creature, int amount)
    {
        const int seed = 1207;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition(enchantment, creature);
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var entrant = (Card)live.Alice.Zones.Hand.CardsView.Single(c => c.Name == creature);
        var blink = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Ephemerate");
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Until(live, livePrompts, await Next(livePrompts),
            p => p.PlayerId == live.Alice.Id && p.LegalActions?.CastableCardIds.Contains(entrant.InstanceId) == true);
        prompt = await Answer(live, livePrompts, prompt, LiveTable.Cast(entrant));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var first = entrant.Ref;
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([live.Bob.Id]));
        prompt = await Until(live, livePrompts, prompt,
            p => p.PlayerId == live.Alice.Id && p.LegalActions?.CastableCardIds.Contains(blink.InstanceId) == true);
        live.LiveStack.Top.Should().BeOfType<TriggeredAbility>().Which.TriggeringObject!.Object.Should().Be(first);
        prompt = await Answer(live, livePrompts, prompt, LiveTable.Cast(blink));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([entrant.InstanceId]));
        prompt = await Until(live, livePrompts, prompt, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var second = entrant.Ref;
        second.Should().NotBe(first);
        prompt = await Answer(live, livePrompts, prompt, new ChooseTargetsCommand([live.Seats[2].Id]));
        live.LiveStack.Count.Should().Be(2);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => ReplayPosition(enchantment, creature),
            game => game.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        var fork = SandboxGame.From(replay.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            replay.LiveStack, replay.Game.Services.TurnState);
        fork.State.IsComplete.Should().BeTrue();
        var forkDamage = new List<DamageDealtEvent>();
        fork.Game.Services.EventBus.Subscribe<DamageDealtEvent>(forkDamage.Add);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        AssertDamage(forkDamage);
        replay.Seats.Select(s => s.LifeTotal).Should().Equal(20, 20, 20);

        await ResolveAndCheck(live, livePrompts, prompt);
        await ResolveAndCheck(replay, replayPrompts, restored);

        void AssertDamage(IReadOnlyList<DamageDealtEvent> damage)
        {
            damage.Select(e => (e.ExplicitSource?.Object, e.TargetPlayer?.Id, e.Amount)).Should()
                .Equal((second, live.Seats[2].Id, amount), (first, live.Bob.Id, amount));
            damage.Should().OnlyContain(e => e.SourceCard!.InstanceId == entrant.InstanceId);
        }

        async Task ResolveAndCheck(GameFacade game, Channel<PromptDto> prompts, PromptDto current)
        {
            var damage = new List<DamageDealtEvent>();
            game.Game.Services.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
            while (game.LiveStack.Count > 0)
                current = await Answer(game, prompts, current, new PassPriorityCommand());
            AssertDamage(damage);
            var life = 20 - amount;
            game.Seats.Select(s => s.LifeTotal).Should().Equal(20, life, life);
        }
    }

    private static GameFacade ReplayPosition(string? enchantment, string creature)
    {
        if (enchantment == "Dragon Tempest")
            return LiveTable.Create(new Seat(Hand: [creature, "Ephemerate"],
                Battlefield: [enchantment, "Dragon Egg", "Dragon Egg", "Mountain", "Wastes", "Plains", "Plains"]),
                new Seat(), new Seat()).Facade;
        if (enchantment is not null)
            return LiveTable.Create(new Seat(Hand: [creature, "Ephemerate"],
                Battlefield: [enchantment, "Forest", "Wastes", "Plains", "Plains"]), new Seat(), new Seat()).Facade;

        var table = LiveTable.Create(new Seat(Hand: [creature, "Ephemerate"],
            Battlefield: ["Forest", "Wastes", "Plains", "Plains"]), new Seat(), new Seat());
        var enters = new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true);
        table.PlaceBuilt(table.Alice, TargetingBearer(table.Alice, enters));
        return table.Facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static async Task<PromptDto> Until(GameFacade game, Channel<PromptDto> queue, PromptDto prompt,
        Func<PromptDto, bool> stop)
    {
        while (!stop(prompt))
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? (GameCommand)new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, queue, prompt, answer);
        }
        return prompt;
    }
}
