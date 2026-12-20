using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ThundermaneInAGameTests
{
    private const int Seed = 349097328;

    [Fact]
    public async Task TheDragonCanBeSacrificedToPayForTheSpellItPermitted()
    {
        var table = LiveTable.Create(new Seat(
            Battlefield: [Dragon, "Phyrexian Tower", "Forest", "Forest"],
            Library: Enumerable.Repeat(Creature, 14).ToArray(), Wastes: 0), new Seat());
        using var facade = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, Dragon);
        var tower = table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Tower");
        var forests = table.Alice.Zones.Battlefield.CardsView.Where(card => card.Name == "Forest");
        var manaSources = forests.Select(card => card.InstanceId).Prepend(tower.InstanceId).ToArray();
        table.PreferNames.Add(Dragon);
        table.ManaAnswer = _ => new ChooseManaCommand(manaSources);
        Permanent? cast = null;
        table.Facade.EventBus.Subscribe<SpellCastEvent>(item =>
        {
            if (item.Spell.Card.Name != Creature) return;
            Assert.Equal(ZoneType.Graveyard, source.Zone);
            cast = Assert.IsAssignableFrom<Permanent>(item.Spell.Card);
            Assert.True(cast.HasEffectiveKeyword("Haste"));
        });
        await table.RunAsync(table.InMain(() =>
        {
            var top = table.Alice.Zones.Library.CardsView[0];
            return new CastSpellCommand(top.InstanceId, [], null, null, WithHaste);
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(cast);
        Assert.Equal(ZoneType.Battlefield, cast.Zone);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancelledTopCastReplaysTheChoiceAndRestoresTheSamePrivateTop(bool haste)
    {
        static GameFacade Table() => LiveTable.Create(
            new Seat(Battlefield: [Dragon, "Glarb, Calamity's Augur", "Forest", "Forest", "Forest", "Forest"],
                Library: Enumerable.Repeat(Creature, 14).ToArray(), Wastes: 0),
            new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(next => prompts.Writer.TryWrite(next));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (live.CurrentPhase != StepStateType.PreCombatMain || prompt.PlayerId != live.Alice.Id
            || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            prompt = await Answer(live, prompts, prompt, Reply(live, prompt));

        var top = (Card)live.Alice.Zones.Library.CardsView[0];
        var expected = top.Ref;
        Assert.Equal(["normal", WithHaste], prompt.LegalActions!.CastOptions!
            .Where(option => option.CardInstanceId == top.InstanceId).Select(option => option.Id));
        var way = haste ? WithHaste : "normal";
        prompt = await Answer(live, prompts, prompt, new CastSpellCommand(top.InstanceId, [], null, null, way));
        Assert.Contains(nameof(CancelCastCommand), prompt.ExpectedKinds);
        AtPayment(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var finishLive = await FinishAfterCancel(live, prompts, prompt, expected, haste);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeats = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(next => repeats.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeats);
        while (repeats.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        AtPayment(replay);
        Assert.Equal(finishLive, await FinishAfterCancel(replay, repeats, restored, expected, haste));
    }

    [Fact]
    public async Task AForkCarriesTheCommittedHasteAndItsPrivateTopPermission()
    {
        using var live = new TestGame();
        live.Place(live.Alice, Dragon);
        var creature = (Permanent)live.Place(live.Alice, Creature, ZoneType.Library);
        var next = live.Place(live.Alice, "Forest", ZoneType.Library);
        live.AddMana(live.Alice, "2GG");
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(creature, []) { LibraryHaste = true }));
        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var caster = fork.Game.Players.Single(seat => seat.Id == live.Alice.Id);
        Assert.NotSame(live.Alice, caster);
        using (fork.UncheckedDriver.Open())
        {
            Assert.Equal(next.InstanceId, caster.Zones.Library.CardsView[0].InstanceId);
            Assert.True(SeatCardView.Of(caster, caster.Zones.Library.CardsView[0]).MayKnowFace);
            await fork.UncheckedDriver.PriorityRoundAsync();
        }
        var resolved = Assert.IsAssignableFrom<Permanent>(caster.Zones.Battlefield.CardsView
            .Single(card => card.InstanceId == creature.InstanceId));
        Assert.True(resolved.HasEffectiveKeyword("Haste"));
        Assert.Equal(ZoneType.Stack, creature.Zone);
    }

    private static void AtPayment(GameFacade game)
    {
        var caster = game.Alice;
        foreach (var view in new[] { game.GetStateFor(caster.Id)!, game.GetStateFor(game.Bob.Id)!, game.GetState() })
        {
            Assert.DoesNotContain("Haste", Assert.Single(view.Stack).Card!.Keywords ?? []);
            Assert.All(Library(view, game), card => Assert.Equal(Guid.Empty, card.InstanceId));
        }
    }

    private static async Task<string> FinishAfterCancel(
        GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, ObjectRef expected, bool haste)
    {
        prompt = await Answer(game, prompts, prompt, new CancelCastCommand());
        while (prompt.PlayerId != game.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        var top = (Permanent)game.Alice.Zones.Library.CardsView[0];
        Assert.Equal(expected, top.Ref);
        Assert.False(top.HasEffectiveKeyword("Haste"));
        Assert.Equal(top.InstanceId, Library(game.GetStateFor(game.Alice.Id)!, game)[0].InstanceId);
        Assert.Equal(Guid.Empty, Library(game.GetStateFor(game.Bob.Id)!, game)[0].InstanceId);
        var announced = 0;
        game.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card != top) return;
            Assert.Equal(haste, top.HasEffectiveKeyword("Haste"));
            announced++;
        });
        prompt = await Answer(game, prompts, prompt,
            new CastSpellCommand(top.InstanceId, [], null, null, haste ? WithHaste : "normal"));
        while (announced == 0 || !game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        Assert.Equal(1, announced);
        Assert.Equal(ZoneType.Battlefield, top.Zone);
        Assert.Equal(haste, top.HasEffectiveKeyword("Haste"));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static IReadOnlyList<CardSnapshotDto> Library(GameStateDto state, GameFacade table) =>
        state.Players.Single(player => player.Id == table.Alice.Id).Library.Cards;

    private static GameCommand Reply(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
        : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
