using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfPtTradeProofTests
{
    private const string Crusher = "Flowstone Crusher";
    private static LineReading Line(string name) => Family.LinesOf(name).Single().Reading;

    // CR 117.7, 602.2, 608.2, 514.2: pay for both activations before the effects resolve one at a time.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StackedActivationsResolveSeparatelyAndExpireTogetherOnAnOpponentsTurn(bool counter)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = (Creature)game.Place(game.Alice, Crusher);
        if (counter) CountersService.Add(card, CounterType.PlusOnePlusOne, 1);
        var (p, t) = Stats(card);
        var seen = new List<(int, int)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => seen.Add(Stats(card)));
        await Activate(game, game.Alice, card, Line(Crusher));
        await Activate(game, game.Alice, card, Line(Crusher));
        Stats(card).Should().Be((p, t));
        game.Services.Stack.GetAll().Should().HaveCount(2);
        await game.ResolveAsync();
        seen.Should().Equal((p + 1, t - 1), (p + 2, t - 2));
        await game.PlayOnAsync(game.Bob, 1, 1);
        Stats(card).Should().Be(counter ? (5, 5) : (4, 4));
    }

    // CR 704.5f, 614.6: moving a creature with zero toughness does not destroy it.
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = PowerUp)]
    public async Task ZeroToughnessMovesTheSourceBeforeItsThirdActivation(bool replacement, bool indestructible, bool shield)
    {
        using var game = new TestGame();
        if (replacement) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var card = (Creature)game.Place(game.Alice, "Viashino Slasher");
        var reading = Line(card.Name);
        if (indestructible) EffectDef.GrantKeywords.GrantTo(card, "indestructible");
        if (shield) card.AddRegenerationShield();
        for (var i = 0; i < 3; i++) await Activate(game, game.Alice, card, reading);
        var seen = new List<((int, int) Stats, ZoneType Zone)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => seen.Add((Stats(card), card.Zone)));
        await game.ResolveAsync();

        var destination = replacement ? ZoneType.Exile : ZoneType.Graveyard;
        seen.Should().Equal(((2, 1), ZoneType.Battlefield), ((3, 0), ZoneType.Battlefield), ((1, 2), destination));
        card.Zone.Should().Be(destination);
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Services.Effects.RegisteredEffects.Should().NotContain(effect => effect.Source == card);
    }

    // CR 704.5g, 616.1: a point of toughness changes whether marked damage is lethal.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ToughnessUp)]
    public async Task ABoostedTyrranaxSurvivesUntilDamageReachesItsNewToughness()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var card = (Creature)game.Place(game.Alice, "Tyrranax");
        var (p, t) = Stats(card);
        await Activate(game, game.Alice, card, Line(card.Name));
        await game.ResolveAsync();
        Stats(card).Should().Be((p - 1, t + 1));
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Flame Slash", "R", card);
        await game.ResolveAsync();
        card.Damage.Should().Be(t);
        card.Zone.Should().Be(ZoneType.Battlefield);
        await ScenarioKit.Cast(game, game.Bob, "Lava Dart", "R", card);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task LoweringToughnessMakesAlreadyMarkedDamageLethal()
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, Crusher);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", card);
        await game.ResolveAsync();
        card.Damage.Should().Be(3);
        card.Zone.Should().Be(ZoneType.Battlefield);
        await Activate(game, game.Alice, card, Line(Crusher));
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Darklit Gargoyle", 1, 2, 3, 1)]
    [InlineData("Yavimaya Ancients", 2, 7, 3, 5)]
    public async Task UnequalDeltasRemainIndependent(string name, int p, int t, int afterP, int afterT)
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, name);
        Stats(card).Should().Be((p, t));
        await Activate(game, game.Alice, card, Line(name));
        await game.ResolveAsync();
        Stats(card).Should().Be((afterP, afterT));
    }

    [Fact]
    public async Task BothWaterServantActivationsHaveIndependentLabelsAndEffects()
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, "Water Servant");
        var (p, t) = Stats(card);
        var lines = Family.LinesOf(card.Name);
        var power = lines.Single(line => Proof.PartitionOf(line.Reading) == PowerUp).Reading;
        var toughness = lines.Single(line => Proof.PartitionOf(line.Reading) == ToughnessUp).Reading;
        Ability(card, power).Label.Should().NotBe(Ability(card, toughness).Label);
        await Activate(game, game.Alice, card, toughness);
        await game.ResolveAsync();
        Stats(card).Should().Be((p - 1, t + 1));
        await Activate(game, game.Alice, card, power);
        await game.ResolveAsync();
        Stats(card).Should().Be((p, t));
    }

    [Fact]
    public async Task ControlChangesWhileTheAbilityIsPending_ThenTheCopyUsesPrintedValues()
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, Crusher);
        var reading = Line(Crusher);
        await Activate(game, game.Alice, card, reading);
        var reference = card.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
        await game.ResolveAsync();
        card.Controller.Should().BeSameAs(game.Bob);
        card.Ref.Should().Be(reference);
        Stats(card).Should().Be((5, 3));

        var copy = (Creature)TokenFactory.CreateCopies(card, game.Bob, 1, game.Services.Zones).Single();
        Stats(copy).Should().Be((4, 4));
        await Activate(game, game.Bob, copy, reading);
        await game.ResolveAsync();
        Stats(copy).Should().Be((5, 3));
        Stats(card).Should().Be((5, 3));

        ScenarioKit.Leave(game, card, ZoneType.Exile);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield);
        card.Ref.Should().NotBe(reference);
        Stats(card).Should().Be((4, 4));
        Stats(copy).Should().Be((5, 3));
    }

    [Fact]
    public async Task AWireCommandCannotActivateAnOpponentsAbility()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Crusher]), new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        using var facade = table.Facade;
        var card = (Creature)table.In(table.Alice, ZoneType.Battlefield, Crusher);
        var attempted = false;
        await table.RunAsync(_ => null, bob: prompt =>
        {
            if (attempted || prompt.PlayerId != table.Bob.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return null;
            attempted = true;
            return new ActivateAbilityCommand(card.InstanceId, Ability(card, Line(Crusher)).Id);
        });
        attempted.Should().BeTrue();
        table.Problems.Should().ContainSingle().Which.Should().StartWith("ActivateAbilityCommand rejected");
        ((Permanent)table.In(table.Bob, ZoneType.Battlefield, "Mountain")).IsTapped.Should().BeFalse();
        Stats(card).Should().Be((4, 4));
    }

    [Fact]
    public async Task TheConcedingControllersPendingActivationLeavesTheStack()
    {
        using var game = new TestGame(carol: new TestSeat());
        var card = (Creature)game.Place(game.Alice, Crusher);
        game.Services.Effects.Register(ControlEffects.Gain(card, game.Carol));
        await Activate(game, game.Carol, card, Line(Crusher));
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        game.Carol.HasLost.Should().BeTrue();
        game.Services.Stack.GetAll().Should().BeEmpty();
        card.Controller.Should().BeSameAs(game.Alice);
        Stats(card).Should().Be((4, 4));
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public async Task AStackForkCanBlinkTheSourceWithoutChangingTheOriginalGame()
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, Crusher);
        var reference = card.Ref;
        await Activate(game, game.Alice, card, Line(Crusher));
        var fork = SandboxGame.From(game.Players, new GameRandom(5971), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var copy = (Creature)fork.State.CardMap[card.InstanceId];
            var copyRef = copy.Ref;
            var zones = copy.Owner!.Game!.Services.Zones;
            zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Exile);
            zones.MoveCard(copy, ZoneType.Exile, ZoneType.Battlefield);
            await fork.Driver.PriorityRoundAsync();
            copy.Ref.Should().NotBe(copyRef);
            Stats(copy).Should().Be((4, 4));
        }

        card.Ref.Should().Be(reference);
        Stats(card).Should().Be((4, 4));
        game.Services.Stack.GetAll().Should().ContainSingle();
        await game.ResolveAsync();
        Stats(card).Should().Be((5, 3));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public async Task EachResolutionRegistersExactlyOneEffect_AndCleanupRemovesThem(int activations)
    {
        using var game = new TestGame();
        var reading = Line(Crusher);
        var definition = CardDefinition.Creature("Trade fixture", "{1}", 1, 101).WithAbility(Family.Define(reading)!.Value[0]);
        var source = game.Place(game.Alice, (Creature)DefinitionBuild.Build(definition, game.Alice));
        for (var i = 0; i < activations; i++) await Activate(game, game.Alice, source, reading);
        await game.ResolveAsync();
        game.Services.Effects.RegisteredEffects.Should().HaveCount(activations);
        Stats(source).Should().Be((1 + activations, 101 - activations));
        await game.PlayOnAsync(game.Alice, 1, 1);
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
        Stats(source).Should().Be((1, 101));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSavedActivationReplaysWithTheSameSourceAndStatsThroughCleanup(bool pending)
    {
        static LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [Crusher, "Mountain"]), new Seat());
        var table = Position();
        using var facade = table.Facade;
        var card = (Creature)table.In(table.Alice, ZoneType.Battlefield, Crusher);
        GameSnapshot? saved = null;
        GameSnapshot? afterCleanup = null;
        var expected = pending ? (4, 4) : (5, 3);
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (facade.CurrentTurn == 2)
            {
                afterCleanup ??= facade.SaveSnapshot();
                Stats(card).Should().Be((4, 4));
            }
            if (saved is not null || prompt.PlayerId != table.Alice.Id || !table.IsMain
                || table.StackCount != (pending ? 1 : 0) || Stats(card) != expected) return;
            if (!pending && !((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mountain")).IsTapped) return;
            saved = facade.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Ability(card, Line(Crusher)).Id)), maxTurns: 2);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        afterCleanup.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var rebuilt = restored.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == Crusher);
        rebuilt.Ref.Incarnation.Should().Be(card.Ref.Incarnation);
        Stats(rebuilt).Should().Be(expected);
        var stack = restored.LiveStack.GetAll();
        if (pending) stack.Should().ContainSingle().Which.Should().BeAssignableTo<IActivatedAbility>().Which.Source.Should().BeSameAs(rebuilt);
        else stack.Should().BeEmpty();

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = restored.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var seat = restored.Seats.Single(s => restored.RemoteAgentOf(s.Id).HasPending).Id;
        GameCommand answer = new PassPriorityCommand();
        while (restored.CurrentTurn == 1)
        {
            await restored.SubmitAsync(answer with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (restored.CurrentTurn == 1 && restored.CurrentPhase == StepStateType.End) Stats(rebuilt).Should().Be((5, 3));
            seat = next.PlayerId;
            answer = next.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) ? new DeclareAttackersCommand([]) : new PassPriorityCommand();
        }
        Stats(rebuilt).Should().Be((4, 4));
        restored.LiveStack.GetAll().Should().BeEmpty();
        restored.SaveSnapshot().Log.Select(e => e.Command.GetType()).Should().Equal(afterCleanup!.Log.Select(e => e.Command.GetType()));
    }
}
