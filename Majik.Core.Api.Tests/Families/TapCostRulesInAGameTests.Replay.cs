using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TapCostRulesInAGameTests
{
    // CR 602.2b, 601.2g–h, 734.1. Choosing mana did not commit the activation.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackOutAtTheTapChoiceReversesTheManaAbility(bool concede)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Black Oak of Odunos", "Swamp", "Memnite", "Hill Giant"]),
            new Seat(), new Seat());
        using var facade = table.Facade;
        var oak = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Black Oak of Odunos");
        var taps = new List<PermanentTappedEvent>();
        var activations = new List<AbilityActivatedEvent>();
        facade.EventBus.Subscribe<PermanentTappedEvent>(taps.Add);
        facade.EventBus.Subscribe<AbilityActivatedEvent>(activations.Add);
        Task? departure = null;
        static bool TapPrompt(PromptDto p) => p.ExpectedKinds.Contains(nameof(ChoiceCommand));
        if (concede)
            table.CancelPrompt = p =>
            {
                if (!TapPrompt(p) || departure is not null) return false;
                departure = facade.ConcedeAsync(table.Alice.Id);
                return true;
            };
        else table.CancelAt = TapPrompt;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(oak.InstanceId, Ability(oak).Id)), maxTurns: 1);
        if (concede) await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        var prompt = table.Prompts.Single(TapPrompt);
        prompt.ExpectedKinds.Should().Contain(nameof(CancelCastCommand));
        table.Prompts.TakeWhile(p => p != prompt).Should().Contain(p => p.ExpectedKinds.Contains(nameof(ChooseManaCommand)));
        taps.Select(e => e.Permanent.Name).Should().Equal(["Swamp"], "the mana ability happened at CR 601.2g, before the choice");
        activations.Should().BeEmpty();
        facade.LiveStack.Count.Should().Be(0);
        if (concede) return;
        var again = table.Prompts.SkipWhile(p => p != prompt).Skip(1).First(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        again.PlayerId.Should().Be(table.Alice.Id);
        table.Alice.ManaPool.Total.Should().Be(0);
        again.LegalActions!.ActivatableAbilities.Should().Contain(a => a.PermanentInstanceId == oak.InstanceId);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(p => !p.IsTapped);
    }

    // CR 113.7a, 400.7, 608.2b. The source and the objects used to pay may go away.
    [Theory]
    [InlineData("source")]
    [InlineData("payer")]
    [InlineData("target")]
    public async Task OnlyBlinkingTheTargetStopsTheRestriction(string blink)
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Alice, "Whirler Rogue");
        var first = Put(game, game.Alice, "Memnite");
        var second = Put(game, game.Alice, "Ornithopter");
        var target = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var taps = game.Record<PermanentTappedEvent>();
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        var card = blink switch { "source" => source, "payer" => first, _ => target };
        var original = card.Ref;
        await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", card);
        await game.ResolveAsync();
        card.Ref.Should().NotBe(original);
        taps.Select(e => e.Permanent).Should().BeEquivalentTo([first, second]);
        first.IsTapped.Should().Be(blink != "payer");
        second.IsTapped.Should().BeTrue();
        CombatRestrictionGames.Offered(game, blocker, target).Should().Be(blink == "target");
    }

    [Fact]
    public async Task ThePaidAbilitySurvivesTheSourceAndDoesNotTapAgain()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Scotty, Chief Engineer");
        var target = Put(game, game.Alice, "Hill Giant");
        var payer = Put(game, game.Alice, "Forest");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        Offered(game, game.Alice, source).Should().BeFalse();
        game.Services.Effects.Register(TypeEffects.AddType(payer, CardType.Artifact));
        Offered(game, game.Alice, source).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        payer.IsTapped.Should().BeTrue();
        Fx.Untap(payer);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        payer.IsTapped.Should().BeFalse();
        CombatRestrictionGames.Offered(game, blocker, target).Should().BeFalse();
    }

    [Fact]
    public async Task TwoLandsThatAreCurrentlyArtifactsEachTriggerOnce()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Whirler Rogue");
        foreach (var land in new[] { Put(game, game.Alice, "City of Brass"), Put(game, game.Alice, "City of Brass") })
            game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Artifact));
        var life = game.Alice.LifeTotal;
        var added = game.Record<StackObjectAddedEvent>();
        (await game.ActivateAsync(game.Alice, Ability(source), source)).Should().BeTrue();
        await game.ResolveAsync();
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().HaveCount(2);
        game.Alice.LifeTotal.Should().Be(life - 2);
    }

    [Fact]
    public async Task NestedForksKeepThePaymentAndCleanUpThePumpIndependently()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var ally = Put(game, game.Alice, "Root-Kin Ally");
        var other = Put(game, game.Alice, "Memnite");
        (await game.ActivateAsync(game.Alice, Ability(ally))).Should().BeTrue();
        await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(6325), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var open = fork.Driver.Open();
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(6325), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        using var inner = nested.Driver.Open();
        foreach (var copy in new[] { fork, nested })
        {
            copy.State.IsComplete.Should().BeTrue();
            ((Permanent)copy.State.CardMap[ally.InstanceId]).GetEffectivePower().Should().Be(5);
            ((Permanent)copy.State.CardMap[other.InstanceId]).IsTapped.Should().BeTrue();
        }
        await nested.Driver.RunTurnAsync(nested.State.PlayerFor(fork.State.PlayerFor(game.Alice)), 2);
        ((Permanent)nested.State.CardMap[ally.InstanceId]).GetEffectivePower().Should().Be(3);
        ((Permanent)nested.State.CardMap[other.InstanceId]).IsTapped.Should().BeFalse();
        ((Permanent)fork.State.CardMap[ally.InstanceId]).GetEffectivePower().Should().Be(5);
        ((Permanent)fork.State.CardMap[other.InstanceId]).IsTapped.Should().BeTrue();
        ally.GetEffectivePower().Should().Be(5);
        other.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task SaveAndReplayReproduceTheTwoChosenPayersBeforeAndAfterResolution()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: ["Root-Kin Ally", "Memnite", "Grizzly Bears"]), new Seat(), new Seat());
        static Permanent Ally(GameFacade game) => (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Root-Kin Ally");
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount) + Ally(game).GetEffectivePower();

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6325));
        var table = Position();
        using var facade = table.Facade;
        var ally = Ally(facade);
        table.KeepOpeningHands = true;
        table.PreferNames.AddRange(["Memnite", "Grizzly Bears"]);
        var saves = new List<(GameSnapshot Save, string Fingerprint)>();
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && ((saves.Count == 0 && table.StackCount == 1) || (saves.Count == 1 && ally.GetEffectivePower() == 5)))
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(ally.InstanceId, Ability(ally).Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        foreach (var (save, fingerprint) in saves)
        {
            var restored = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6325));
            using var replay = await GameFacade.FromSnapshot(restored, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(fingerprint);
            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsTapped)
                .Select(p => p.Name).Should().BeEquivalentTo(["Memnite", "Grizzly Bears"]);
            if (Ally(replay).GetEffectivePower() == 3)
                replay.LiveStack.GetAll().Should().ContainSingle().Which.Should().BeOfType<StackActivation>();
            else replay.LiveStack.Count.Should().Be(0);
        }
    }
}
