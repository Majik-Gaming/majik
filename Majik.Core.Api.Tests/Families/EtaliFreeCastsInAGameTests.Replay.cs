using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EtaliFreeCastsInAGameTests
{
    private static bool EtaliCastOffer(PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.ChoiceView is { Min: 0, Max: 1 }
        && prompt.Label == "Choose the next spell to cast for free";

    [Fact]
    public async Task AReplayAfterTheFirstCastReoffersASecondSpellThatNowHasATarget()
    {
        const int seed = 348849299;
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Battlefield: [Etali]), SpellLibrary("Counterspell"), SpellLibrary("Hill Giant"));
        }

        var table = Position();
        table.KeepOpeningHands = true;
        using var game = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, Etali).InstanceId);
        GameSnapshot? saved = null;
        ObjectRef counter = default;
        var offers = new List<string[]>();
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);
        table.Observe = prompt =>
        {
            if (!EtaliCastOffer(prompt)) return;
            offers.Add(prompt.ChoiceOptions!.Select(option => option.Label).ToArray());
            if (offers.Count != 2) return;
            counter = Assert.IsAssignableFrom<Card>(Assert.Single(table.Bob.Zones.Exile.CardsView)).Ref;
            saved = game.SaveSnapshot();
        };
        await table.RunAsync(_ => null);
        table.Problems.Should().BeEmpty();
        offers.Should().HaveCount(2);
        Assert.Single(offers[0]).Should().Contain("Hill Giant");
        Assert.Single(offers[1]).Should().Contain("Counterspell");
        casts.Select(cast => cast.Spell.Card!.Name).Should().Equal("Hill Giant", "Counterspell");
        table.Bob.Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == "Counterspell");
        table.Carol.Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == "Hill Giant");

        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(offer => prompts.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
        var declined = Assert.IsAssignableFrom<Card>(Assert.Single(replay.Bob.Zones.Exile.CardsView));
        declined.Ref.Should().Be(counter);
        var selected = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) selected = later;
        EtaliCastOffer(selected).Should().BeTrue();
        selected.ChoiceOptions!.Select(option => option.Id).Should().Equal(declined.InstanceId);
        await replay.SubmitAsync(new ChoiceCommand(selected.ChoiceView!.Kind, []) { PlayerId = selected.PlayerId })
            .WaitAsync(HangGuard.Bound);
        while (!(await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound))
            .ExpectedKinds.Contains(nameof(PassPriorityCommand))) { }
        declined.Zone.Should().Be(ZoneType.Exile);
        Assert.Single(replay.LiveStack.GetAll().OfType<ISpell>()).Card!.Name.Should().Be("Hill Giant");
    }

    [Fact]
    public async Task CancellingOneSpellLeavesItExiledAndLetsTheOtherSpellBeCast()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Etali]), SpellLibrary("Lightning Bolt"), SpellLibrary("Hill Giant"));
        using var game = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, Etali).InstanceId);
        table.PreferNames.Add("Lightning Bolt");
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand));
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().ContainSingle(prompt => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
            && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        casts.Select(cast => cast.Spell.Card!.Name).Should().Equal("Hill Giant");
        table.Bob.Zones.Exile.CardsView.Should().ContainSingle(card => card.Name == "Lightning Bolt");
    }

    [Fact]
    public async Task ADepartingOwnerIsRemovedFromAnAlreadyOpenCastOffer()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Etali]), SpellLibrary("Grizzly Bears"), SpellLibrary("Hill Giant"));
        using var game = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, Etali).InstanceId);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (!EtaliCastOffer(prompt) || departure is not null) return false;
            prompt.ChoiceOptions.Should().HaveCount(2);
            departure = game.ConcedeAsync(table.Carol.Id);
            return true;
        };
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        await table.RunAsync(_ => null);

        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Carol.HasLost.Should().BeTrue();
        var offers = table.Prompts.Where(EtaliCastOffer).ToArray();
        offers.Should().HaveCount(2);
        Assert.Single(offers[1].ChoiceOptions!).Label.Should().Contain("Grizzly Bears");
        casts.Select(cast => cast.Spell.Card!.Name).Should().Equal("Grizzly Bears");
    }

    [Fact]
    public async Task TheControllerMayCastOneHalfOfAnOpponentsSplitCard()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Etali]),
            SpellLibrary("Wear // Tear") with { Battlefield = ["Glorious Anthem", "Sol Ring"] });
        using var game = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, Etali).InstanceId);
        var anthem = table.In(table.Bob, ZoneType.Battlefield, "Glorious Anthem");
        table.PreferTargets.Add(anthem.InstanceId);
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions?.FirstOrDefault(mode => mode.Text.Contains("Tear", StringComparison.Ordinal)) is { } tear)
                table.ModeAnswer = tear.Index;
        };

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        table.Prompts.Where(EtaliCastOffer).Should().ContainSingle();
        table.Prompts.Should().Contain(prompt => prompt.ModeOptions != null
            && prompt.ModeOptions.Any(mode => mode.Text.Contains("Tear", StringComparison.Ordinal)));
        casts.Should().ContainSingle();
        anthem.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheControllerMayCastTheAdventureOfAnOpponentsCard()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Etali]), SpellLibrary("Bonecrusher Giant"));
        using var game = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, Etali).InstanceId);
        table.PreferTargets.Add(table.Bob.Id);
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions?.FirstOrDefault(mode => mode.Text.Contains("Stomp", StringComparison.Ordinal)) is { } stomp)
                table.ModeAnswer = stomp.Index;
        };

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        table.Prompts.SelectMany(prompt => prompt.ModeOptions ?? []).Select(mode => mode.Text)
            .Should().Contain(text => text.Contains("Stomp", StringComparison.Ordinal));
        table.Bob.LifeTotal.Should().Be(12);
        table.Bob.Zones.Exile.CardsView.Should().ContainSingle(card => card.Name == "Bonecrusher Giant");
    }

    [Fact]
    public async Task AQueuedAttackTriggerCanBeForkedBeforeTheExile()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Etali);
        var land = PutOnTop(game, game.Alice, "Forest");
        var creature = PutOnTop(game, game.Bob, "Hill Giant");
        game.Services.EventBus.Publish(new CreatureAttacksEvent(source, game.Bob));
        var fork = SandboxGame.From(game.Players, new GameRandom(348849299), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueChoice(_ => []);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var copied = fork.State.CardMap[creature.InstanceId];

        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        copied.Zone.Should().Be(ZoneType.Exile);
        fork.State.CardMap[land.InstanceId].Zone.Should().Be(ZoneType.Exile);
        creature.Zone.Should().Be(ZoneType.Library);

        game.Script(game.Alice).QueueChoice(cards => [Assert.Single(cards)]);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        copied.Zone.Should().Be(ZoneType.Exile);
    }

    private static Seat SpellLibrary(string name) => new(Library: Enumerable.Repeat(name, 12).ToArray(), Wastes: 0);
}
