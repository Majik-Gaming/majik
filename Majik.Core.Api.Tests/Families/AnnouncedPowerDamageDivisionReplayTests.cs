using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedPowerDamageDivisionReplayTests
{
    private const string Onslaught = "Monstrous Onslaught";
    private const int Seed = 183;

    [Theory]
    [InlineData(Onslaught, 5, 2)]
    [InlineData("Fury", 4, 2)]
    [InlineData("Fury", 4, 4)]
    public async Task PendingAndStackedDivisionsReplayWithTheSameShares(string name, int amount, int seats)
    {
        var triggered = name != Onslaught;
        GameFacade Position() => LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
            [new Seat(Hand: [name], Battlefield: [.. Enumerable.Repeat(triggered ? "Mountain" : "Forest", 5), "Shivan Dragon"]),
                new Seat(Battlefield: ["Colossal Dreadmaw", "Wall of Stone", "Grizzly Bears", "Hill Giant", "Llanowar Elves"]),
                .. (seats == 4 ? new[] { new Seat(), new Seat() } : [])]).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == name);
        var prompt = await Next(prompts);
        while (prompt.TargetsView is null)
        {
            Assert.DoesNotContain(nameof(ChooseXCommand), prompt.ExpectedKinds);
            var action = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? LiveTable.Cast(card) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, action);
        }

        Assert.Equal(0, prompt.TargetsView.MinTargets);
        Assert.Equal(amount, prompt.TargetsView.MaxTargets);
        var allCreatures = live.Seats.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(card => card.IsEffectivelyCreature()).Select(card => card.InstanceId).ToArray();
        Assert.Equal(triggered ? 7 : 6, allCreatures.Length);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            live.SubmitAsync(new ChooseTargetsCommand(allCreatures) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));
        prompt = await Answer(live, prompts, prompt,
            new ChooseTargetsCommand([Target(live, "Colossal Dreadmaw").InstanceId, Target(live, "Wall of Stone").InstanceId]));
        var pending = Save(live);
        prompt = await Divide(live, prompts, prompt, triggered, amount, secondShare: 2);
        var stacked = Save(live);
        var expected = await Resolve(live, prompts, prompt, amount, secondShare: 2);

        foreach (var (snapshot, needsDivision, secondShare) in new[] { (pending, true, 2), (stacked, false, 2), (pending, true, 1) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (needsDivision) restored = await Divide(replay, replayPrompts, restored, triggered, amount, secondShare);
            var actual = await Resolve(replay, replayPrompts, restored, amount, secondShare);
            if (secondShare == 2) Assert.Equal(expected, actual);
            else
            {
                Assert.NotEqual(expected, actual);
                Assert.Equal(2, Target(live, "Wall of Stone").MarkedDamage);
            }
        }
    }

    [Fact]
    public async Task ADepartureDuringDivisionReopensTheChoiceWithTheSmallerTotal()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Onslaught], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest", "Llanowar Elves"]),
            new Seat(Battlefield: ["Shivan Dragon"]), new Seat(Battlefield: ["Colossal Dreadmaw", "Wall of Stone"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Onslaught);
        var witness = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Shivan Dragon");
        facade.Game.Services.Effects.Register(ControlEffects.Gain(witness, table.Alice));
        var first = table.In(table.Carol, ZoneType.Battlefield, "Colossal Dreadmaw");
        var second = table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone");
        var damage = new List<DamageDealtEvent>();
        facade.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hit => damage.Add(hit));
        Task? leaving = null;
        table.CancelPrompt = prompt =>
        {
            if (leaving is not null || prompt.DamageDivisionView is null) return false;
            Assert.Equal(5, prompt.DamageDivisionView.TotalDamage);
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        table.TargetAnswer = _ => new ChooseTargetsCommand(leaving is null
            ? [first.InstanceId, second.InstanceId] : [first.InstanceId]);
        table.DivisionAnswer = _ => new ChooseDamageDivisionCommand([new(first.InstanceId, 1)]);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell))).WaitAsync(HangGuard.Bound);
        await Assert.IsAssignableFrom<Task>(leaving).WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.Equal(new[] { 5, 1 }, table.Prompts.Where(prompt => prompt.DamageDivisionView is not null)
            .Select(prompt => prompt.DamageDivisionView!.TotalDamage));
        var only = Assert.Single(damage, hit => hit.SourceCard == spell);
        Assert.Same(first, only.TargetCard);
        Assert.Equal(1, only.Amount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task FuryKeepsOnlyLegalRecipientsWhenASeatConcedesDuringDivision(int departingSeat)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Fury"], Battlefield: [.. Enumerable.Repeat("Mountain", 5)]),
            new Seat(Battlefield: ["Colossal Dreadmaw"]), new Seat(Battlefield: ["Wall of Stone"]), new Seat());
        using var game = table.Facade;
        var fury = table.In(table.Alice, ZoneType.Hand, "Fury");
        var first = table.In(table.Bob, ZoneType.Battlefield, "Colossal Dreadmaw");
        var second = table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone");
        var hits = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.DamageDivisionView is null) return false;
            Assert.Equal(4, prompt.DamageDivisionView.TotalDamage);
            departure = game.ConcedeAsync(game.Seats[departingSeat].Id);
            return true;
        };
        table.TargetAnswer = prompt => new ChooseTargetsCommand(
            [.. new[] { first.InstanceId, second.InstanceId }
                .Where(id => prompt.Candidates?.Any(candidate => candidate.InstanceId == id) == true)]);
        table.DivisionAnswer = prompt => new ChooseDamageDivisionCommand(
            [.. prompt.DamageDivisionView!.Targets.Select((target, index) => new DamageDivisionAllocationDto(target.TargetId,
                index == 0 ? 5 - prompt.DamageDivisionView.Targets.Count : 1))]);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(fury))).WaitAsync(HangGuard.Bound);
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        var allocations = hits.Where(hit => hit.SourceCard == fury).Select(hit => (hit.TargetInstanceId, hit.Amount));
        (Guid, int)[] expected = departingSeat switch
        {
            0 => [],
            1 => [(second.InstanceId, 4)],
            _ => [(first.InstanceId, 3), (second.InstanceId, 1)],
        };
        Assert.Equal(expected, allocations);
    }

    private static async Task<PromptDto> Divide(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        bool triggered, int amount, int secondShare)
    {
        var division = Assert.IsType<DamageDivisionViewDto>(prompt.DamageDivisionView);
        Assert.Equal(amount, division.TotalDamage);
        var first = Target(game, "Colossal Dreadmaw");
        var second = Target(game, "Wall of Stone");
        Assert.Equal(new[] { first.InstanceId, second.InstanceId }, division.Targets.Select(target => target.TargetId));
        prompt = await Answer(game, prompts, prompt,
            new ChooseDamageDivisionCommand([new(second.InstanceId, secondShare), new(first.InstanceId, amount - secondShare)]));
        if (!triggered)
        {
            Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
            prompt = await Answer(game, prompts, prompt, new ChooseManaCommand([]));
        }
        var shares = triggered ? Assert.IsType<TriggeredAbility>(game.LiveStack.Top).ChosenDamageDivision
            : Assert.IsType<Spell>(game.LiveStack.Top).ChosenDamageDivision;
        Assert.Equal([amount - secondShare, secondShare], shares!.Select(share => share.Amount));
        return prompt;
    }

    private static async Task<(string State, string Events)> Resolve(GameFacade game, Channel<PromptDto> prompts,
        PromptDto prompt, int amount, int secondShare)
    {
        var hits = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        var first = Target(game, "Colossal Dreadmaw");
        var second = Target(game, "Wall of Stone");
        Assert.Equal(amount - secondShare, first.MarkedDamage);
        Assert.Equal(secondShare, second.MarkedDamage);
        Assert.Equal([(first.InstanceId, amount - secondShare), (second.InstanceId, secondShare)],
            hits.Select(hit => (hit.TargetCard!.InstanceId, hit.Amount)));
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true),
            string.Join(",", hits.Select(hit => (hit.SourceCard?.InstanceId, hit.TargetCard?.InstanceId, hit.Amount))));
    }

    private static Permanent Target(GameFacade game, string name) =>
        (Permanent)game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == name);

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
