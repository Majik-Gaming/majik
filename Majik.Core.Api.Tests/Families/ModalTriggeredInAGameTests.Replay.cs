using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ModalTriggeredInAGameTests
{
    private const string Sweeper = "Day of Judgment";
    private const string Copier = "Triggered Ability Copy Fixture";
    private const int Seed = 348754113;

    [Fact]
    public async Task UnavailableMiddleModeKeepsItsPrintedIndexAndReasonThroughReplay()
    {
        const int seed = 348998862;
        const string knight = "Knight of Autumn";
        static GameFacade Table()
        {
            var table = LiveTable.Create(new Seat(Hand: [knight], Battlefield: ["Forest", "Plains", "Forest"]), new Seat());
            table.KeepOpeningHands = true;
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(held => held.Name == knight);
        var offer = await Next(prompts);
        while (offer.ModeOptions is null)
        {
            var cast = offer.LegalActions?.CastOptions?.FirstOrDefault(option => option.CardInstanceId == card.InstanceId);
            var command = cast is not null ? new CastSpellCommand(card.InstanceId, [], null, null, cast.Id)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? (GameCommand)new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        offer.ModeOptions.Select(mode => (mode.Index, mode.IsChoosable)).Should().Equal((0, true), (1, false), (2, true));
        offer.ModeOptions[1].UnavailableReason.Should().Contain("artifact or enchantment");
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        await GainLife(live, prompts, offer);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeats = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(prompt => repeats.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeats);
        while (repeats.Reader.TryRead(out var later)) restored = later;
        restored.ModeOptions.Should().Equal(offer.ModeOptions);
        await GainLife(replay, repeats, restored);

        static async Task GainLife(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            var life = game.Alice.LifeTotal;
            prompt = await Answer(game, channel, prompt, new ChooseModeCommand(2));
            Assert.Equal(2, Assert.Single(Firings(game)).Mode);
            while (!game.LiveStack.IsEmpty)
                prompt = await Answer(game, channel, prompt, new PassPriorityCommand());
            game.Alice.LifeTotal.Should().Be(life + 4);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACombatDeclarationReplaysBeforeAndAfterTheModeChoice(bool saveAfterChoice)
    {
        const int seed = 348998861;
        static GameFacade Table() => LiveTable.Create(new Seat(Battlefield: [Gargaroth]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));

        var source = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Gargaroth);
        var offer = await Next(prompts);
        while (offer.ModeOptions is null)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Seats[3].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }
        offer.PlayerId.Should().Be(live.Alice.Id);
        live.LiveStack.IsEmpty.Should().BeTrue();
        offer.ModeOptions.Should().HaveCount(3);
        var lifeBefore = live.Alice.LifeTotal;
        if (saveAfterChoice) offer = await Answer(live, prompts, offer, new ChooseModeCommand(1));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, offer);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeats = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(prompt => repeats.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeats);
        while (repeats.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(offer.PlayerId);
        restored.ModeOptions.Should().BeEquivalentTo(offer.ModeOptions);
        (await Finish(replay, repeats, restored)).Should().Be(expected);

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            if (prompt.ModeOptions is not null)
                prompt = await Answer(game, channel, prompt, new ChooseModeCommand(1));
            var firing = Assert.Single(Firings(game));
            firing.Mode.Should().Be(1);
            firing.Controller.Should().Be(game.Alice.Id);
            while (!game.LiveStack.IsEmpty)
                prompt = await Answer(game, channel, prompt, new PassPriorityCommand());
            game.Alice.LifeTotal.Should().Be(lifeBefore + 3);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentDeathsChooseBeforePriorityAndACopyReplaysTheChosenMode(bool saveAfterCopy)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));

        var active = live.Seats[3];
        var spell = active.Zones.Hand.GetCards().Single(card => card.Name == Sweeper);
        var prompt = await Next(prompts);
        while (live.CurrentPhase != StepStateType.PreCombatMain || prompt.PlayerId != active.Id
               || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));

        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(spell));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        while (prompt.ModeOptions is null)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));

        CheckOffer(prompt, active.Id);
        live.LiveStack.IsEmpty.Should().BeTrue();
        var secondOffer = await Answer(live, prompts, prompt, new ChooseModeCommand(1));
        CheckOffer(secondOffer, live.Alice.Id);
        var activeChoice = Assert.Single(Firings(live));
        activeChoice.Controller.Should().Be(active.Id);
        activeChoice.Mode.Should().Be(1);

        var checkpoint = saveAfterCopy ? await AnnounceSecondAndCopy(live, prompts, secondOffer) : secondOffer;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var ready = saveAfterCopy ? checkpoint : await AnnounceSecondAndCopy(live, prompts, secondOffer);
        var stacked = Firings(live);
        AssertChoices(live, stacked);
        var expected = await ResolveReplayPosition(live, prompts, ready);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeats = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, ReplayPosition,
            facade => facade.SubscribePrompts(prompt => repeats.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeats);
        while (repeats.Reader.TryRead(out var later)) restored = later;
        restored.PlayerId.Should().Be(checkpoint.PlayerId);
        restored.ExpectedKinds.Should().Equal(checkpoint.ExpectedKinds);
        restored.ModeOptions.Should().BeEquivalentTo(checkpoint.ModeOptions);
        if (!saveAfterCopy) restored = await AnnounceSecondAndCopy(replay, repeats, restored);
        Firings(replay).Should().Equal(stacked);
        AssertChoices(replay, Firings(replay));
        (await ResolveReplayPosition(replay, repeats, restored)).Should().Be(expected);
    }

    private static GameFacade ReplayPosition()
    {
        var facade = LiveTable.Create(new Seat(Battlefield: [Atsushi]), new Seat(), new Seat(),
            new Seat(Hand: [Sweeper], Battlefield: [Atsushi, "Plains", "Plains", "Plains", "Plains"])).Facade;
        var controller = facade.Bob;
        var copier = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(Copier, "{1}").Build(), controller);
        copier.AddAbility(new ActivatedAbility(copier, controller, effects: [Fx.Inline("Copy the active player's trigger", () =>
        {
            var original = facade.LiveStack.TargetableEntries().OfType<StackEntry>()
                .Single(entry => entry.Controller == facade.Seats[3]);
            OntoTheStack.CopyTriggeredMode(facade.LiveStack, original, controller, facade.EventBus);
        })]));
        facade.Game.Place(controller, copier, ZoneType.Battlefield);
        return facade;
    }

    private static void CheckOffer(PromptDto prompt, Guid controller)
    {
        prompt.PlayerId.Should().Be(controller);
        prompt.ExpectedKinds.Should().Contain(nameof(ChooseModeCommand)).And.NotContain(nameof(PassPriorityCommand));
        prompt.ModeOptions.Should().Equal(new ModeOptionDto(0, ExileMode), new ModeOptionDto(1, TreasureMode));
    }

    private static async Task<PromptDto> AnnounceSecondAndCopy(GameFacade game, Channel<PromptDto> prompts, PromptDto offer)
    {
        CheckOffer(offer, game.Alice.Id);
        var prompt = await Answer(game, prompts, offer, new ChooseModeCommand(0));
        while (prompt.PlayerId != game.Bob.Id)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        Assert.Null(prompt.ModeOptions);
        var artifact = game.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == Copier);
        var activation = Assert.Single(artifact.Abilities.OfType<ActivatedAbility>());
        prompt = await Answer(game, prompts, prompt, new ActivateAbilityCommand(artifact.InstanceId, activation.Id));
        while (game.LiveStack.Top is ActivatedAbility)
        {
            Assert.Null(prompt.ModeOptions);
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        }
        Assert.Null(prompt.ModeOptions);
        return prompt;
    }

    private static (Guid Entry, Guid Trigger, Guid Controller, int Mode, int? ReplaySlot)[] Firings(GameFacade game) =>
        game.LiveStack.GetAll().OfType<TriggeredAbility>().Zip(game.LiveStack.GetEntryIds(), (trigger, id) =>
            (id, trigger.Id, trigger.Controller.Id, Assert.Single(trigger.ModeOfEntry(id)!.Value.Choice),
                trigger.ReplayTriggerSlot)).ToArray();

    private static void AssertChoices(GameFacade game, (Guid Entry, Guid Trigger, Guid Controller, int Mode, int? ReplaySlot)[] firings)
    {
        firings.Select(firing => (firing.Controller, firing.Mode)).Should().Equal((game.Seats[3].Id, 1), (game.Alice.Id, 0), (game.Bob.Id, 1));
        firings.Select(firing => firing.Entry).Should().OnlyHaveUniqueItems();
        firings.Select(firing => firing.Trigger).Should().OnlyHaveUniqueItems();
        firings[2].ReplaySlot.Should().NotBe(firings[0].ReplaySlot);
        game.SaveSnapshot().Log.Count(action => action.Command is ChooseModeCommand).Should().Be(2);
    }

    private static async Task<string> ResolveReplayPosition(GameFacade game, Channel<PromptDto> prompts, PromptDto ready)
    {
        var cards = game.Alice.Zones.Library.GetCards().Take(2).ToArray();
        while (!game.LiveStack.IsEmpty)
        {
            Assert.Null(ready.ModeOptions);
            ready = await Answer(game, prompts, ready, new PassPriorityCommand());
        }
        game.Alice.Zones.Exile.GetCards().Should().Equal(cards);
        game.Seats.Select(TreasureCount).Should().Equal(0, 3, 0, 3);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
