using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PayAndTapTargetProofTests
{
    [Theory]
    [InlineData("hexproof", false)]
    [InlineData("shroud", false)]
    [InlineData("protection from white", false)]
    [InlineData("hexproof", true)]
    [InlineData("shroud", true)]
    [InlineData("protection from white", true)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TargetabilityAtAnnouncementAndResolution(string keyword, bool inResponse)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spare = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "W");
        if (inResponse)
        {
            (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
            EffectDef.GrantKeywords.GrantTo(target, keyword);
        }
        else
        {
            EffectDef.GrantKeywords.GrantTo(target, keyword);
            var script = game.Script(game.Alice);
            game.SetAgent(game.Alice, new TargetAgent(script, request =>
            {
                request.LegalCandidates.Should().Contain(spare).And.NotContain(target);
                return [];
            }));
            (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeFalse();
            game.SetAgent(game.Alice, script);
        }
        await game.ResolveAsync();
        target.IsTapped.Should().BeFalse();
        spare.IsTapped.Should().BeFalse();
        source.IsTapped.Should().Be(inResponse);
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(inResponse ? "" : "W")));
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAlreadyTappedTargetResolvesWithoutAnotherTap(bool tapInResponse)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Master Decoy");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        target.Counters.Add(CounterType.Stun);
        game.AddMana(game.Alice, "W");
        if (!tapInResponse) Fx.Tap(target, game.Bob);
        var taps = game.Record<PermanentTappedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        if (tapInResponse) Fx.Tap(target, game.Bob);
        await game.ResolveAsync();
        target.IsTapped.Should().BeTrue();
        target.Counters.Count(CounterType.Stun).Should().Be(1);
        taps.Count(tap => tap.Permanent == target).Should().Be(tapInResponse ? 1 : 0);
        resolved.Should().ContainSingle("CR 701.26a makes the tap a no-op while the target remains legal");
    }

    [Fact]
    public async Task SelfTargetAndFriendlyHexproofAreLegal()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Master Decoy");
        EffectDef.GrantKeywords.GrantTo(source, "hexproof");
        game.AddMana(game.Alice, "W");
        var taps = game.Record<PermanentTappedEvent>();
        (await game.ActivateAsync(game.Alice, Ability(source), source)).Should().BeTrue();
        await game.ResolveAsync();
        taps.Select(tap => tap.Permanent).Should().Equal(source);
    }

    [Theory]
    [InlineData("Blinding Mage", false)]
    [InlineData("Blinding Mage", true)]
    [InlineData("Clockwork Drawbridge", false)]
    [InlineData("Clockwork Drawbridge", true)]
    public async Task ANewCreatureSourceNeedsHaste(string name, bool stolen)
    {
        using var game = new TestGame();
        var source = stolen ? (Permanent)game.Place(game.Bob, name) : (Permanent)game.Enter(game.Alice, name);
        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var target = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "2W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeFalse("CR 302.6 restricts the creature paying the tap cost");
        source.IsTapped.Should().BeFalse();
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Script(game.Alice).DiscardQueuedAnswers();
        EffectDef.GrantKeywords.GrantTo(source, "haste");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue("CR 702.10 allows the activation");
        await game.ResolveAsync();
        target.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdentityMattersWhenTheTargetLeavesOrReturns(bool blink)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var reference = target.Ref;
        var spare = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        if (blink) await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", target);
        else game.Leave(target, ZoneType.Graveyard);
        await game.ResolveAsync();
        target.Ref.Should().NotBe(reference, "CR 400.7");
        target.IsTapped.Should().BeFalse();
        spare.IsTapped.Should().BeFalse();
        game.Services.Stack.GetAll().Should().BeEmpty();
        source.IsTapped.Should().BeTrue();
    }

    [Theory(Skip = "Blocked by Majik-Gaming/majik#5938")]
    [InlineData("Master Decoy")]
    [InlineData("Blinding Mage")]
    public async Task IllegalActivationDoesNotEmitAResolutionEvent(string card)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, card);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var resolved = game.Record<StackObjectResolvedEvent>();
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        EffectDef.GrantKeywords.GrantTo(target, "hexproof");
        await game.ResolveAsync();
        resolved.Count.Should().Be(0, "CR 608.2b prevents resolution");
    }

    [Theory]
    [InlineData("white", 20, true)]
    [InlineData("life", 18, true)]
    [InlineData("low life", 1, false)]
    [InlineData("replacement", 16, true)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task PhyrexianPaymentAndLifeLossReplacement(string route, int expectedLife, bool expectedActivation)
    {
        using var game = new TestGame(alice: new TestSeat(Life: route == "low life" ? 1 : null));
        var source = (Permanent)game.Place(game.Alice, "Blinding Souleater");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (route == "white") game.AddMana(game.Alice, "W");
        if (route == "replacement")
            game.Services.Replacements.Register<LifeLossIntent>(
                new LambdaReplacement<LifeLossIntent>((loss, _) => loss.Target == game.Alice,
                    (loss, _) => loss with { Amount = 2 * loss.Amount }));
        var taps = game.Record<PermanentTappedEvent>();
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().Be(expectedActivation);
        game.Alice.LifeTotal.Should().Be(expectedLife);
        game.Services.Stack.GetAll().Should().HaveCount(expectedActivation ? 1 : 0);
        await game.ResolveAsync();
        target.IsTapped.Should().Be(expectedActivation);
        taps.Select(tap => tap.Permanent).Should().Equal(expectedActivation ? [source, target] : []);
    }

    [Theory]
    [InlineData("2", false)]
    [InlineData("2R", false)]
    [InlineData("2W", true)]
    public async Task ManaAndATappableSourceAreBothNeeded(string mana, bool tapped)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Akroan Jailer");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (tapped) Fx.Tap(source, game.Alice);
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(mana)));
        source.IsTapped.Should().Be(tapped);
        target.IsTapped.Should().BeFalse();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Fact]
    public async Task SpinningWheelCannotPayBothTapCostsWithItself()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Spinning Wheel");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "4");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("4")));
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData("W", false)]
    [InlineData("C", true)]
    public async Task ColorlessCostNeedsColorlessMana(string mana, bool canPay)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Artifact("Colorless payment subject", "{1}")
            .WithAbility(PayAndTapTargetFamily.Frame("{C}")).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().Be(canPay);
        await game.ResolveAsync();
        target.IsTapped.Should().Be(canPay);
    }

    [Fact]
    public async Task PermanentBecomingACopyPaysWithTheReceiver()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var receiver = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        CopyEffects.RegisterCopy(game.Services.Effects, receiver, original);
        game.AddMana(game.Bob, "W");
        (await game.ActivateAsync(game.Bob, Ability(receiver), target)).Should().BeFalse("CR 302.6 applies to the new bearer");
        game.Script(game.Bob).DiscardQueuedAnswers();
        receiver.ClearSummoningSickness();
        (await game.ActivateAsync(game.Bob, Ability(receiver), target)).Should().BeTrue();
        await game.ResolveAsync();
        receiver.IsTapped.Should().BeTrue();
        target.IsTapped.Should().BeTrue();
        original.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnActivationCopyPaysNothingAndResolvesItsOwnTarget(bool redirect)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var taps = game.Record<PermanentTappedEvent>();
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        var original = (StackActivation)game.Services.Stack.Top!;
        StackActivation duplicate;
        if (redirect)
        {
            game.Script(game.Bob).QueueTargets([second]);
            var decisions = new Majik.Core.Decisions.AgentDecisions(game.Script);
            duplicate = await OntoTheStack.CopyActivationAsync(game.Services.Stack, original, game.Bob,
                game.Services.EventBus, game.Context(game.Bob), decisions);
        }
        else duplicate = OntoTheStack.CopyActivation(game.Services.Stack, original, game.Bob, game.Services.EventBus);
        duplicate.ChosenTargets.Single().Should().Equal(redirect ? second : target);
        await game.ResolveAsync();
        taps.Select(tap => tap.Permanent).Should().Equal(redirect ? [source, second, target] : [source, target]);
        taps.Last().CausedBy.Should().BeSameAs(redirect ? game.Alice : game.Bob);
    }

    [Theory]
    [InlineData("target", false)]
    [InlineData("activator", false)]
    [InlineData("bystander", true)]
    public async Task ThirdSeatUsesItsOwnChoiceAndCostsBeforeAPlayerLeaves(string leave, bool shouldTap)
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, "Blinding Mage");
        source.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Carol, "W");
        (await game.ActivateAsync(game.Carol, Ability(source), target)).Should().BeTrue();
        game.Script(game.Carol).TargetRequestsSeen.Should().ContainSingle();
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        game.Script(game.Bob).TargetRequestsSeen.Should().BeEmpty();
        var depart = game.Game.ConcedeWhenNextChecked(leave == "target" ? game.Bob : leave == "activator" ? game.Carol : game.Alice);
        await game.ResolveAsync();
        await depart;
        target.IsTapped.Should().Be(shouldTap);
    }

    [Fact]
    public async Task OneEffectTapProducesOneTriggerPerSeatInApnapOrder()
    {
        using var game = new TestGame(carol: new TestSeat());
        game.SetTurn(game.Bob);
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, "Blinding Mage");
        source.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        foreach (var seat in game.Players)
        {
            var watcher = game.Place(seat, "Hill Giant");
            game.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(watcher, seat,
                new EventTriggerCondition<PermanentTappedEvent>((evt, _) => evt.Permanent == target)));
        }
        var added = game.Record<StackObjectAddedEvent>();
        game.AddMana(game.Carol, "W");
        (await game.ActivateAsync(game.Carol, Ability(source), target)).Should().BeTrue();
        await game.ResolveAsync();
        added.Select(evt => evt.StackObject).OfType<TriggeredAbility>().Select(trigger => trigger.Controller)
            .Should().Equal(game.Bob, game.Carol, game.Alice);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public async Task AChoiceMadeInTheLiveGameIsRecheckedIndependentlyInAFork()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var forkedTarget = (Permanent)fork.State.CardMap[target.InstanceId];
            EffectDef.GrantKeywords.GrantTo(forkedTarget, "hexproof");
            await fork.Driver.PriorityRoundAsync();
            forkedTarget.IsTapped.Should().BeFalse();
        }
        await game.ResolveAsync();
        target.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingControlKeepsAValidTargetButLosingCreatureTypeDoesNot(bool becomesArtifact)
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var targetBefore = target.Ref;
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        if (becomesArtifact)
        {
            var artifact = (Permanent)game.Place(game.Carol, "Trip Noose");
            CopyEffects.RegisterCopy(game.Services.Effects, target, artifact);
            target.IsEffectivelyCreature().Should().BeFalse();
        }
        else game.Services.Effects.Register(ControlEffects.Gain(target, game.Carol));
        await game.ResolveAsync();
        target.Ref.Should().Be(targetBefore);
        target.IsTapped.Should().Be(!becomesArtifact);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewTripNooseCanTapUnlessItsSicknessMattersAsACreature(bool animate)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, "Trip Noose");
        var target = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        if (animate) TypeEffects.RegisterLandAnimation(game.Services.Effects, source, null, 4, 4, grantsHaste: false);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().Be(!animate);
        await game.ResolveAsync();
        target.IsTapped.Should().Be(!animate);
        source.IsTapped.Should().Be(!animate);
    }

    [Fact]
    public async Task APlainArtifactAndCardsOutsideTheBattlefieldAreNotCreaturesToTarget()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Trip Noose");
        game.Place(game.Bob, "Plains");
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).ActivatableAbilities
            .Should().NotContain(offer => offer.PermanentInstanceId == source.InstanceId);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeFalse();
        game.Script(game.Alice).TargetRequestsSeen.SelectMany(request => request.LegalCandidates).Should().BeEmpty();
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("2")));
    }

    [Fact]
    public async Task BothObjectsCanLeaveAndReturnTogetherWithoutRestoringTheHeldTarget()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Mage");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var oldSource = source.Ref;
        var oldTarget = target.Ref;
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        var context = ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null);
        await game.Services.Zones.MoveCardsToAsync([new(source, ZoneType.Exile), new(target, ZoneType.Exile)], context);
        await game.Services.Zones.MoveCardsToAsync(
            [new(source, ZoneType.Battlefield, game.Alice), new(target, ZoneType.Battlefield, game.Bob)], context);
        await game.ResolveAsync();
        moves.Where(move => move.FromZone == ZoneType.Battlefield).Select(move => move.Card).Should().Equal(source, target);
        source.Ref.Should().NotBe(oldSource);
        target.Ref.Should().NotBe(oldTarget);
        source.IsTapped.Should().BeFalse();
        target.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task TwoLifeLossReplacementsApplyInChosenOrderAndTheOneShotIsConsumed()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Blinding Souleater");
        var second = (Permanent)game.Place(game.Alice, "Blinding Souleater");
        var firstTarget = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var secondTarget = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>((loss, _) => loss.Target == game.Alice,
            (loss, _) => loss with { Amount = loss.Amount + 1 }, oneShot: true, tag: "Increase by one"));
        game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>((loss, _) => loss.Target == game.Alice,
            (loss, _) => loss with { Amount = loss.Amount * 2 }, tag: "Double the loss"));
        var script = game.Script(game.Alice);
        var asked = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        game.SetAgent(game.Alice, new ReplacementAgent(script, asked, answer));
        var taps = game.Record<PermanentTappedEvent>();
        var activation = Task.Run(() => game.ActivateAsync(game.Alice, Ability(source), firstTarget));
        try
        {
            (await asked.Task.WaitAsync(HangGuard.Bound)).Should().HaveCount(2);
            game.Services.Stack.GetAll().Should().BeEmpty();
            game.Alice.LifeTotal.Should().Be(20);
            taps.Should().BeEmpty();
        }
        finally
        {
            answer.TrySetResult(0);
        }
        (await activation.WaitAsync(HangGuard.Bound)).Should().BeTrue();
        game.SetAgent(game.Alice, script);
        var firstLife = game.Alice.LifeTotal;
        firstLife.Should().BeOneOf(14, 15);
        game.Services.Stack.GetAll().Should().ContainSingle();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, Ability(second), secondTarget)).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(firstLife - 4);
        await game.ResolveAsync();
        taps.Select(tap => tap.Permanent).Should().Equal(source, firstTarget, second, secondTarget);
    }

    private sealed class ReplacementAgent(
        ScriptedAgent script,
        TaskCompletionSource<IReadOnlyList<string>> asked,
        TaskCompletionSource<int> answer) : StubAgent, IPlayerAgent
    {
        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            script.ChooseTargetsAsync(context, request, ct);

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);

        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct)
        {
            asked.SetResult(orders);
            return answer.Task.WaitAsync(ct);
        }
    }
}
