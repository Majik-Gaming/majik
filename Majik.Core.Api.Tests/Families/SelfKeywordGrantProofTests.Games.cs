using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfKeywordGrantProofTests
{
    [Theory]
    [InlineData("Skithiryx, the Blight Dragon", "Haste")]
    [InlineData("Flinthoof Boar", "Haste")]
    [InlineData("Boros Reckoner", "First strike")]
    public async Task AFactoryGrantCannotFollowTheSourceThroughExile(string name, string keyword)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = Table.Of(game).Put(name);
        var before = source.Ref;
        CombatAbilities.HasKeyword(source, keyword).Should().BeFalse();
        await Activate(game, game.Carol, source, Reading(name, keyword));
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        source.Ref.Should().NotBe(before);
        CombatAbilities.HasKeyword(source, keyword).Should().BeFalse("it returned as a new object (CR 400.7)");
        game.Carol.ManaPool.Total.Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
    }

    [Fact]
    public async Task CounteringThePaidGrantLeavesReckonerWithoutFirstStrike()
    {
        using var game = Table.New();
        var source = Table.Of(game).Put(ReckonerStillOpen);
        await Activate(game, game.Alice, source, Reading(source.Name, "First strike"));
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0);
        game.Alice.ManaPool.Total.Should().Be(0);
        CombatAbilities.HasFirstStrike(source).Should().BeFalse("the countered ability never resolved (CR 701.6)");
    }

    [Theory]
    [InlineData("Mantis Engine", "Flying", "First strike")]
    [InlineData("Death-Hood Cobra", "Reach", "Deathtouch")]
    [InlineData("Thornling", "Haste", "Trample")]
    [InlineData("Thornling", "Haste", "Indestructible")]
    public async Task TwoEqualCostsCanGrantTwoDistinctKeywords(string name, string first, string second)
    {
        using var game = Table.New();
        var source = Table.Of(game).Put(name);
        await Activate(game, game.Alice, source, Reading(name, first));
        await game.ResolveAsync();
        CombatAbilities.HasKeyword(source, first).Should().BeTrue();
        CombatAbilities.HasKeyword(source, second).Should().BeFalse();
        await Activate(game, game.Alice, source, Reading(name, second));
        await game.ResolveAsync();
        CombatAbilities.HasKeyword(source, first).Should().BeTrue();
        CombatAbilities.HasKeyword(source, second).Should().BeTrue();
    }

    [Fact]
    public async Task AHybridGrantCanBePaidWithOneOfEachColor()
    {
        using var game = Table.New();
        var rider = Table.Of(game).Put("Resolute Rider");
        var ability = Ability(rider, Reading(rider.Name, "Lifelink"));
        game.AddMana(game.Alice, "WB");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        CombatAbilities.HasLifelink(rider).Should().BeTrue();
        CombatAbilities.HasIndestructible(rider).Should().BeFalse();
    }

    [Fact]
    public async Task TheSingleLineBinderOffersSlaughterDronesColorlessActivation()
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, "Slaughter Drone");
        var reading = Reading(source.Name);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, Ability(source, reading))).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Alice.EmptyManaPool();
        await Activate(game, game.Alice, source, reading);
        await game.ResolveAsync();
        CombatAbilities.HasDeathtouch(source).Should().BeTrue();
    }

    [Fact]
    public async Task ANewTappedSourceCanActivateAndCancelledPaymentLeavesTheLandUntapped()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, Swarm);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.Tap();
        var activation = Ability(source, Reading());
        var swamp = (Permanent)game.Place(game.Bob, "Swamp");
        game.Script(game.Bob).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActivateAsync(game.Bob, activation));
        swamp.IsTapped.Should().BeFalse();
        game.Services.Stack.Count.Should().Be(0);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();

        await Activate(game, game.Bob, source, Reading());
        await ScenarioKit.Cast(game, game.Alice, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        game.Bob.ManaPool.Total.Should().Be(0);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        await Activate(game, game.Bob, source, Reading());
        await game.ResolveAsync();
        source.IsTapped.Should().BeTrue();
        CombatAbilities.HasDeathtouch(source).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task TheSourceAndAbilityControllerLeaveIndependently(int leavingSeat, bool grants)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, Swarm);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await Activate(game, game.Bob, source, Reading());
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        var leaving = game.Players[leavingSeat];
        _ = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        leaving.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        CombatAbilities.HasDeathtouch(source).Should().Be(grants);
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherPlayersCopyKeepsTheSourceAndHasItsOwnResolution(bool counterCopy)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, Swarm);
        await Activate(game, game.Alice, source, Reading());
        var stack = game.Services.Stack;
        var original = (StackActivation)stack.Top!;
        var copy = OntoTheStack.CopyActivation(stack, original, game.Carol, game.Services.EventBus);
        game.Carol.ManaPool.Total.Should().Be(0);
        copy.Source.Should().BeSameAs(source);
        stack.Count.Should().Be(2);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        if (counterCopy) await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", copy);
        var counts = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => counts.Add(game.Services.Effects.RegisteredEffects.Count));
        await game.ResolveAsync();
        counts.Should().Equal(counterCopy ? [0, 1] : [1, 2]);
        CombatAbilities.HasDeathtouch(source).Should().BeTrue();
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch", false)]
    [InlineData(Swarm, "Deathtouch", true)]
    [InlineData(Keeper, RedProtection, false)]
    [InlineData(Keeper, RedProtection, true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Marker)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ProtectionObject)]
    public async Task ADepartedSourceCannotGetTheAbilityEvenIfItReturns(string name, string keyword, bool returns)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, name);
        var reference = source.Ref;
        await Activate(game, game.Alice, source, Reading(name, keyword));
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        if (returns) game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        source.Ref.Should().NotBe(reference);
        source.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Exile);
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse("it returned as a new object (CR 400.7)");
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task TwoDeparturesLeaveOnlyTheThirdSourceEligible()
    {
        using var game = Table.New();
        var sources = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, Swarm)).ToArray();
        foreach (var source in sources) await Activate(game, game.Alice, source, Reading());
        game.Services.Zones.MoveCardsTo([new ZoneMove(sources[0], ZoneType.Exile), new ZoneMove(sources[1], ZoneType.Exile)]);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        sources.Select(CombatAbilities.HasDeathtouch).Should().Equal(false, false, true);
        game.Services.Effects.RegisteredEffects.Should().ContainSingle();
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch", false, false)]
    [InlineData(Swarm, "Deathtouch", true, false)]
    [InlineData(Swarm, "Deathtouch", true, true)]
    [InlineData(Keeper, RedProtection, false, false)]
    [InlineData(Keeper, RedProtection, true, false)]
    [InlineData(Keeper, RedProtection, true, true)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Marker)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ProtectionObject)]
    public async Task AReplacedDepartureGrantsOnlyIfTheSameObjectStays(
        string name, string keyword, bool holdsChoice, bool preventsMove)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, name);
        var reference = source.Ref;
        await Activate(game, game.Alice, source, Reading(name, keyword));
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = 0;
        bool Applies(ZoneMoveIntent intent) => ReferenceEquals(intent.Card, source) && intent.ToZone == ZoneType.Graveyard;
        ZoneMoveIntent? Replace(ZoneMoveIntent intent)
        {
            applied++;
            return preventsMove ? null : intent with { ToZone = ZoneType.Exile };
        }

        if (holdsChoice)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => Applies(intent), (intent, _) => Replace(intent),
                async (intent, _, _) =>
                {
                    asked.SetResult();
                    await release.Task;
                    return Replace(intent);
                }, oneShot: true));
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => Applies(intent), (intent, _) => intent with { ToZone = ZoneType.Hand }, oneShot: true));
            game.Script(game.Alice).QueueReplacementOrder(0);
        }
        else
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => Applies(intent), (intent, _) => Replace(intent), oneShot: true));
        }
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", source);
        var resolving = game.ResolveAsync();
        try
        {
            if (holdsChoice)
            {
                await asked.Task.WaitAsync(HangGuard.Bound);
                source.Ref.Should().Be(reference);
                source.Zone.Should().Be(ZoneType.Battlefield);
                resolving.IsCompleted.Should().BeFalse();
                SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
                applied.Should().Be(0);
            }
        }
        finally
        {
            release.TrySetResult();
            await resolving.WaitAsync(HangGuard.Bound);
        }
        applied.Should().Be(1);
        game.Alice.ManaPool.Total.Should().Be(0);
        if (!preventsMove)
        {
            source.Zone.Should().Be(ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
            source.Ref.Should().NotBe(reference);
        }
        else source.Ref.Should().Be(reference);
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().Be(preventsMove);
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch", false)]
    [InlineData(Swarm, "Deathtouch", true)]
    [InlineData(Keeper, RedProtection, false)]
    [InlineData(Keeper, RedProtection, true)]
    public async Task LayerSixUsesEachResolutionTimestampEvenAfterATypeChange(string name, string keyword, bool removeLast)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, name);
        await Activate(game, game.Alice, source, Reading(name, keyword));
        await Activate(game, game.Alice, source, Reading(name, keyword));
        game.Services.Effects.Register(TypeEffects.NotACreature(source));
        var markers = new List<bool>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ =>
        {
            markers.Add(SelfKeywordGrantProof.HasGrant(source, keyword));
            if (markers.Count != 1 || removeLast) return;
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
            SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
        });
        await game.ResolveAsync();
        markers.Should().Equal(true, true);
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeTrue();
        if (removeLast) game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().Be(!removeLast);
    }

    [Fact]
    public async Task OneCombatDamageDestroysTheFourToughnessBlocker()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put("Mardu Hateblade");
        var blocker = (Permanent)game.Place(game.Bob, "Giant Spider");
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        await Activate(game, game.Alice, source, Reading(source.Name));
        await game.ResolveAsync();
        var combat = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [source], (blocker, source));
        combat.DealtBy(source, blocker).Should().Be(1);
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        combat.Refused.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch")]
    [InlineData(Keeper, RedProtection)]
    public async Task CleanupKeepsTheIndependentIndefiniteGrantAndBlinkShedsBothGrants(string name, string keyword)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, name);
        var reference = source.Ref;
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
        var indefinite = keyword == RedProtection
            ? AbilityEffects.Gains(source, GrantedAbility.Protection("red"), untilEndOfTurn: false)
            : AbilityEffects.Grant(source, keyword);
        game.Services.Effects.Register(indefinite);
        await Activate(game, game.Alice, source, Reading(name, keyword));
        await game.ResolveAsync();
        game.Services.Effects.RegisteredEffects.Should().HaveCount(2);
        await game.PlayOnAsync(game.Alice, 1, 1);
        game.Services.Effects.RegisteredEffects.Should().ContainSingle();
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeTrue();
        await Activate(game, game.Alice, source, Reading(name, keyword));
        await game.ResolveAsync();
        game.Services.Effects.RegisteredEffects.Should().HaveCount(2);
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        source.Ref.Should().NotBe(reference);
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch", 1, 1)]
    [InlineData(Keeper, RedProtection, 1, 1)]
    [InlineData(Swarm, "Deathtouch", 8, 1)]
    [InlineData(Keeper, RedProtection, 8, 1)]
    [InlineData(Swarm, "Deathtouch", 32, 1)]
    [InlineData(Keeper, RedProtection, 32, 1)]
    [InlineData(Swarm, "Deathtouch", 1, 32)]
    [InlineData(Keeper, RedProtection, 1, 32)]
    [InlineData(Swarm, "Deathtouch", 8, 32)]
    [InlineData(Keeper, RedProtection, 8, 32)]
    [InlineData(Swarm, "Deathtouch", 32, 32)]
    [InlineData(Keeper, RedProtection, 32, 32)]
    public async Task EachResolutionRegistersOneGrantAndCleanupReleasesIt(string name, string keyword, int activations, int bystanders)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Bob);
        var source = (Permanent)game.Place(game.Alice, name);
        var crowd = Enumerable.Range(0, bystanders).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        for (var i = 0; i < activations; i++) await Activate(game, game.Alice, source, Reading(name, keyword));
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
        var counts = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => counts.Add(game.Services.Effects.RegisteredEffects.Count));
        await game.ResolveAsync();
        counts.Should().Equal(Enumerable.Range(1, activations));
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeTrue();
        crowd.Should().OnlyContain(bystander => !SelfKeywordGrantProof.HasGrant(bystander, keyword));
        await game.PlayOnAsync(game.Bob, 1, 1);
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
    }

    [Theory]
    [InlineData(Swarm, "Deathtouch", 0)]
    [InlineData(Keeper, RedProtection, 0)]
    [InlineData(Swarm, "Deathtouch", 1)]
    [InlineData(Keeper, RedProtection, 1)]
    [InlineData(Swarm, "Deathtouch", 2)]
    [InlineData(Keeper, RedProtection, 2)]
    public async Task ForksHandleTheGrantBeforePaymentWhilePendingAndAfterResolution(string name, string keyword, int phase)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, name);
        if (phase > 0) await Activate(game, game.Alice, source, Reading(name, keyword));
        if (phase == 2) await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(6100), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var copy = (Permanent)fork.State.CardMap[source.InstanceId];
        if (phase == 1)
        {
            var issue = fork.State.StackCopyIssues.Should().ContainSingle().Which;
            issue.Reasons.Should().Be(StackCopyReason.UnsupportedActivation);
            issue.EntryId.Should().Be(game.Services.Stack.TopEntryId!.Value);
            Assert.Throws<IncompleteStackCopyException>(() => fork.Driver);
            SelfKeywordGrantProof.HasGrant(copy, keyword).Should().BeFalse();
            return;
        }

        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open())
        {
            SelfKeywordGrantProof.HasGrant(copy, keyword).Should().Be(phase == 2);
            var zones = fork.Game.Services.Zones;
            zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Exile);
            zones.MoveCard(copy, ZoneType.Exile, ZoneType.Battlefield);
            SelfKeywordGrantProof.HasGrant(copy, keyword).Should().BeFalse();
        }
        SelfKeywordGrantProof.HasGrant(source, keyword).Should().Be(phase == 2);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }
}
