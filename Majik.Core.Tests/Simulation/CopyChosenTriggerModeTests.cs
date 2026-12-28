using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class CopyChosenTriggerModeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingCombatTriggersChooseAndRecheckTargetsForTheirOwnDamagedPlayer(bool reverse)
    {
        using var game = NewGame(fourthSeat: true);
        var bobRing = (Permanent)game.Place(game.Bob, "Sol Ring");
        var carolRing = (Permanent)game.Place(game.Carol, "Sol Ring");
        var source = PlaceCombatSource(game);
        (Player Player, int Amount, Permanent Ring)[] hits =
            [(game.Bob, 3, bobRing), (game.Carol, 7, carolRing)];
        if (reverse) Array.Reverse(hits);
        var targeted = game.Record<TargetsChosenEvent>();
        using (game.Game.EnterScope())
        {
            foreach (var (player, amount, ring) in hits)
            {
                game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, player, amount));
                game.Script(game.Alice).QueueMode(1);
                game.Script(game.Alice).QueueTargets([ring]);
            }
        }
        await Announce(game);

        var entries = game.Services.Stack.TargetableEntries().OfType<StackEntry>().ToArray();
        entries.Should().HaveCount(2);
        targeted.Select(e => ((Target)e.Targets.Single()).TargetObject).Should().Equal(hits.Select(hit => hit.Ring));
        for (var i = 0; i < entries.Length; i++)
        {
            var firing = (TriggeredAbility)entries[i].Object;
            firing.TriggeringAmount.Should().Be(hits[i].Amount);
            firing.TriggeringPlayer.Should().BeSameAs(hits[i].Player);
            firing.ModeOfEntry(entries[i].Id)!.Value.Choice.Should().Equal(1);
            var slots = firing.HeldTargetsForChange.Slots;
            slots.Should().HaveCount(3);
            slots[0].Should().BeEmpty();
            slots[1].Should().ContainSingle().Which.Chosen.Should().BeSameAs(hits[i].Ring);
            slots[2].Should().BeEmpty();
            targeted[i].StackObject.Should().BeSameAs(firing);
            var prompt = game.Script(game.Alice).TargetRequestsSeen[i];
            prompt.LegalCandidates.Should().Equal(hits[i].Ring);
            prompt.RequirementCount.Should().Be(1);
        }
        var wrongEntry = new StackEntry(entries[0].Object, entries[1].Id);
        var copyWrongEntry = () => OntoTheStack.CopyTriggeredMode(game.Services.Stack, wrongEntry, game.Alice, game.Services.EventBus);
        copyWrongEntry.Should().Throw<InvalidOperationException>();
        TriggerProgram.Select((TriggeredAbility)wrongEntry.Object, TriggerSite.StackSupplied, wrongEntry.Id)
            .Should().Be(TriggerCarry.Unsupported);

        game.Services.Effects.Register(ControlEffects.Gain(carolRing, game.Bob));
        await game.ResolveAsync();
        bobRing.Zone.Should().Be(ZoneType.Graveyard);
        carolRing.Zone.Should().Be(ZoneType.Battlefield);
        targeted.Should().HaveCount(2);
        Outcome(game.Alice).Should().Be((20, 0));
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    public async Task AnEntryModeOffersOnlyLegalModesAndCollectsOnlyTheChosenTargets(bool artifact, int mode, int targetCount)
    {
        using var game = NewGame();
        var ring = artifact ? game.Place(game.Bob, "Sol Ring") : null;
        var source = await EnterWithModes(game, new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Put a +1/+1 counter on this creature.", default,
                new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1)),
            DestroyArtifact(TargetSpec.Artifact()))));
        var script = game.Script(game.Alice);
        script.QueueMode(mode);
        if (targetCount > 0) script.QueueTargets([ring!]);
        var targeted = game.Record<TargetsChosenEvent>();
        await Announce(game);

        var firing = (TriggeredAbility)game.Services.Stack.Top!;
        firing.ModeOfEntry(firing.Id)!.Value.Choice.Should().Equal(targetCount);
        firing.HeldTargetsForChange.Slots.Select(slot => slot.Count).Should().Equal(0, targetCount);
        script.TargetRequestsSeen.Should().HaveCount(targetCount);
        targeted.Should().HaveCount(targetCount);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1 - targetCount);
        if (ring is not null) ring.Zone.Should().Be(targetCount == 1 ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Fact]
    public async Task NoLegalModeLeavesNoFiringOrTargetAnnouncement()
    {
        using var game = NewGame();
        var modes = new EffectDef.Modal(1, 1, Seq.Of(DestroyArtifact(TargetSpec.Artifact()),
            new ModeDef("Destroy target land.", Seq.Of(TargetSpec.Land()), new EffectDef.Destroy(new Affected.Target(0)))));
        await EnterWithModes(game, modes);
        var added = game.Record<StackObjectAddedEvent>();
        var targeted = game.Record<TargetsChosenEvent>();
        await Announce(game);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        added.Should().BeEmpty();
        targeted.Should().BeEmpty();
    }

    [Fact]
    public async Task ChoosingZeroOptionalTargetsStillResolvesTheMode()
    {
        using var game = NewGame();
        game.Place(game.Bob, "Sol Ring");
        var optional = new ModeDef("Destroy up to one target artifact, then draw a card.",
            Seq.Of(TargetSpec.Artifact().UpTo(1)),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Destroy(new Affected.Target(0)), Choice().Modes[1].Effect)));
        await EnterWithModes(game, new EffectDef.Modal(1, 1, Seq.Of(Choice().Modes[0], optional)));
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([]);
        var targeted = game.Record<TargetsChosenEvent>();
        await Announce(game);
        var firing = (TriggeredAbility)game.Services.Stack.Top!;
        firing.HeldTargetsForChange.Slots.Select(slot => slot.Count).Should().Equal(0, 0);
        targeted.Should().BeEmpty();
        await game.ResolveAsync();
        Outcome(game.Alice).Should().Be((20, 1));
    }

    [Fact]
    public async Task AModeKeepsEachIndependentRequirementInItsOwnSlot()
    {
        using var game = NewGame();
        var ring = game.Place(game.Bob, "Sol Ring");
        var creature = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var both = new ModeDef("Destroy target artifact and target creature.", Seq.Of(TargetSpec.Artifact(), TargetSpec.Creature()),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Destroy(new Affected.Target(0)),
                new EffectDef.Destroy(new Affected.Target(1)))));
        await EnterWithModes(game, new EffectDef.Modal(1, 1, Seq.Of(Choice().Modes[0], both, Choice().Modes[1])));
        var script = game.Script(game.Alice);
        script.QueueMode(1);
        script.QueueTargets([ring]);
        script.QueueTargets([creature]);
        await Announce(game);
        script.TargetRequestsSeen.Select(r => (r.RequirementIndex, r.RequirementCount)).Should().Equal((0, 2), (1, 2));
        var firing = (TriggeredAbility)game.Services.Stack.Top!;
        firing.HeldTargetsForChange.Slots.Select(slot => slot.Count).Should().Equal(0, 1, 1, 0);

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(creature, "Hexproof"));
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopiesKeepOrChangeTheTargetAndCarryTheExactChoiceThroughNestedForks(bool supplied)
    {
        using var game = NewGame(fourthSeat: true);
        var ring = game.Place(game.Bob, "Sol Ring");
        var other = game.Place(game.Bob, "Sol Ring");
        game.Place(game.Carol, "Sol Ring");
        var source = PlaceCombatSource(game);
        var sourceObject = source.Ref;
        using (game.Game.EnterScope())
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 7));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Players[3]));
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([ring]);
        await Announce(game);
        game.Leave(source, ZoneType.Graveyard);

        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        var targeted = game.Record<TargetsChosenEvent>();
        var kept = OntoTheStack.CopyTriggeredMode(stack, original, game.Carol, game.Services.EventBus);
        var script = game.Script(game.Players[3]);
        script.QueueTargets([other]);
        var changed = await OntoTheStack.CopyTriggeredModeAsync(stack, original, game.Players[3], game.Services.EventBus,
            game.Context(), AgentDecisions.Of(script));
        script.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().BeEquivalentTo([ring, other]);
        targeted.Select(e => ((Target)e.Targets.Single()).TargetObject).Should().Equal(ring, other);
        ((TriggeredAbility)original.Object).HeldTargetsForChange.Slots[1].Single().Chosen.Should().BeSameAs(ring);
        original.Controller.Should().BeSameAs(game.Alice);

        var fork = Fork(game.Game, supplied);
        var child = Fork(fork.Game, !supplied);
        foreach (var branch in new[] { fork, child })
        {
            branch.State.IsComplete.Should().BeTrue();
            var entries = branch.Game.Services.Stack.TargetableEntries().OfType<StackEntry>().ToArray();
            entries.Select(entry => entry.Id).Should().Equal(original.Id, kept.Id, changed.Id);
            entries.Select(entry => entry.Controller.Id).Should().Equal(game.Alice.Id, game.Carol.Id, game.Players[3].Id);
            var firings = entries.Select(entry => (TriggeredAbility)entry.Object).ToArray();
            firings.Should().OnlyContain(firing => firing.TriggeringAmount == 7 && firing.TriggeringPlayer == branch.Game.Players[1]);
            firings.Select(firing => firing.SourceObjectOf(firing.Id)).Should().OnlyContain(sourceRef => sourceRef == sourceObject);
            firings.Select(firing => firing.ModeOfEntry(firing.Id)!.Value.Choice.Single()).Should().Equal(1, 1, 1);
            firings.Select(firing => firing.HeldTargetsForChange.Slots[1].Single().Chosen).Should().Equal(
                branch.State.CardMap[ring.InstanceId], branch.State.CardMap[ring.InstanceId], branch.State.CardMap[other.InstanceId]);
        }

        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        child.State.CardMap[ring.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        child.State.CardMap[other.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        ring.Zone.Should().Be(ZoneType.Battlefield);
        other.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyCanKeepAStaleTargetWithoutAnnouncingAnObjectThatLeft(bool concede)
    {
        using var game = NewGame(fourthSeat: true);
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        var originalRef = ring.Ref;
        var source = PlaceCombatSource(game);
        using (game.Game.EnterScope())
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 3));
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([ring]);
        await Announce(game);
        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        if (concede) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        else
        {
            game.Leave(ring, ZoneType.Exile);
            await game.EnterAsync(game.Bob, ring);
        }

        var targeted = game.Record<TargetsChosenEvent>();
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Carol, game.Services.EventBus);
        copy.HeldTargetsForChange.Slots[1].Single().Object.Should().Be(originalRef);
        targeted.Should().BeEmpty();
        await game.ResolveAsync();
        if (!concede) ring.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AReentrantCopyPublishesItsTargetsAgainstItsOwnEntry()
    {
        using var game = NewGame(fourthSeat: true);
        var ring = game.Place(game.Bob, "Sol Ring");
        var source = PlaceCombatSource(game);
        using (game.Game.EnterScope())
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 3));
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([ring]);
        await Announce(game);

        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        var targeted = game.Record<TargetsChosenEvent>();
        TriggeredAbility? nested = null;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (added.StackObject.Controller == game.Carol)
                nested = OntoTheStack.CopyTriggeredMode(stack, new StackEntry(added.StackObject, added.EntryId!.Value),
                    game.Players[3], game.Services.EventBus);
        });
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Carol, game.Services.EventBus);

        nested.Should().NotBeNull();
        targeted.Select(e => (e.TargetingEntry!.Id, ((Target)e.Targets.Single()).TargetObject))
            .Should().Equal((nested!.Id, ring), (copy.Id, ring));
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task ACopyResolvesTheSameModeForItsOwnController(int mode, bool differentController)
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        var trace = new List<ModalResolution>();
        game.Game.ProofObservers = new(Modal: trace.Add);
        var sourceObject = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        game.Script(game.Alice).QueueMode(mode);
        await Announce(game);

        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        var controller = differentController ? game.Carol : game.Alice;
        var added = game.Record<StackObjectAddedEvent>();
        var targeted = game.Record<TargetsChosenEvent>();
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, controller, game.Services.EventBus);
        added.Should().ContainSingle().Which.EntryId.Should().Be(copy.Id);
        targeted.Should().BeEmpty();
        copy.Id.Should().NotBe(original.Id);
        copy.RegisteredOriginal.Should().BeSameAs(copy);
        copy.ReplayTriggerSlot.Should().NotBe(((TriggeredAbility)original.Object).ReplayTriggerSlot);
        copy.Controller.Should().BeSameAs(controller);
        copy.Source.Should().BeSameAs(source);
        copy.SourceObjectOf(copy.Id).Should().Be(sourceObject);
        copy.ModeOfEntry(copy.Id)!.Value.Choice.Should().Equal(mode);
        stack.Contains(original).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);

        game.Script(controller).QueueMode(1 - mode);
        await game.ResolveAsync();
        trace.Should().HaveCount(2).And.OnlyContain(result => result.Modes.Count == 1 && result.Modes[0] == mode);
        Outcome(game.Alice).Should().Be(Expected(mode, differentController ? 1 : 2));
        Outcome(game.Carol).Should().Be(Expected(mode, differentController ? 1 : 0));
    }

    [Fact]
    public async Task ARepeatedTriggersCopiesUseTheModeAndIncarnationOfEachExactEntry()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        var trigger = source.Abilities.OfType<TriggeredAbility>().Single();
        var firstSource = source.Ref;
        game.Services.Triggers.EnqueuePending(trigger);
        game.Leave(source, ZoneType.Hand);
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        var secondSource = source.Ref;
        secondSource.Should().NotBe(firstSource);
        game.Services.Triggers.EnqueuePending(trigger);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(1);
        await Announce(game);

        var stack = game.Services.Stack;
        var entries = stack.TargetableEntries().OfType<StackEntry>().ToArray();
        var firings = entries.Select(entry => (TriggeredAbility)entry.Object).ToArray();
        firings.Should().HaveCount(2).And.OnlyContain(entry => entry.IsFiringOf(trigger));
        firings.Select(entry => entry.ReplayTriggerSlot).Should().OnlyHaveUniqueItems();
        firings[0].Should().NotBeSameAs(firings[1]);
        var firstCopy = OntoTheStack.CopyTriggeredMode(stack, entries[0], game.Bob, game.Services.EventBus);
        var secondCopy = OntoTheStack.CopyTriggeredMode(stack, entries[1], game.Carol, game.Services.EventBus);

        firstCopy.SourceObjectOf(firstCopy.Id).Should().Be(firstSource);
        firstCopy.ModeOfEntry(firstCopy.Id)!.Value.Choice.Should().Equal(0);
        secondCopy.SourceObjectOf(secondCopy.Id).Should().Be(secondSource);
        secondCopy.ModeOfEntry(secondCopy.Id)!.Value.Choice.Should().Equal(1);
        stack.Remove(entries[0]).Should().BeTrue();
        stack.Remove(new StackEntry(secondCopy, secondCopy.Id)).Should().BeTrue();
        await game.ResolveAsync();

        Outcome(game.Alice).Should().Be((20, 1));
        Outcome(game.Bob).Should().Be((23, 0));
        Outcome(game.Carol).Should().Be((20, 0));
    }

    [Fact]
    public async Task TwoCopiesOfTheSameModeKeepTheCombatAmountOfTheirOwnFiring()
    {
        using var game = NewGame(fourthSeat: true);
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Deal that much damage to each other opponent.", default, new EffectDef.DealDamage(
                DamagedPlayers.OpponentsExceptTriggeringPlayer, new QuantityDef.TriggeringCombatDamage())),
            Choice().Modes[1]));
        var frame = new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent), modes);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Combat Bearer", "{1}", 2, 2).WithAbility(frame).Build(), game.Alice));
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 3));
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 7));
        }
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);

        var stack = game.Services.Stack;
        var entries = stack.TargetableEntries().OfType<StackEntry>().ToArray();
        entries.Select(entry => ((TriggeredAbility)entry.Object).TriggeringAmount).Should().Equal(3, 7);
        var seven = OntoTheStack.CopyTriggeredMode(stack, entries[1], game.Players[3], game.Services.EventBus);
        var three = OntoTheStack.CopyTriggeredMode(stack, entries[0], game.Carol, game.Services.EventBus);
        stack.Remove(entries[0]).Should().BeTrue();
        stack.Remove(entries[1]).Should().BeTrue();

        var fork = Fork(game.Game, supplied: true);
        var child = Fork(fork.Game, supplied: false);
        child.State.IsComplete.Should().BeTrue();
        var copied = child.Game.Services.Stack.GetAll().Cast<TriggeredAbility>().ToArray();
        copied.Select(firing => (firing.Id, firing.ReplayTriggerSlot, firing.TriggeringAmount))
            .Should().Equal((seven.Id, seven.ReplayTriggerSlot, 7), (three.Id, three.ReplayTriggerSlot, 3));
        copied.Should().OnlyContain(firing => firing.TriggeringPlayer == child.Game.Players[1]);
        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        child.Game.Players.Select(player => player.LifeTotal).Should().Equal(10, 20, 13, 17);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(10, 20, 13, 17);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemovedHandleCannotCopyALaterFiringOfTheSameAbility(bool counter)
    {
        using var game = NewGame();
        var frame = new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall, Choice());
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Landfall Bearer", "{1}", 2, 2).WithAbility(frame).Build(), game.Alice));
        var stack = game.Services.Stack;
        async Task<StackEntry> PlayLand(string name, int mode)
        {
            var land = game.Place(game.Alice, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Script(game.Alice).QueueMode(mode);
            await Announce(game);
            return stack.TargetableEntries().OfType<StackEntry>().Single();
        }

        var first = await PlayLand("Mountain", 0);
        if (counter) stack.Remove(first).Should().BeTrue();
        else await game.ResolveAsync();
        stack.Contains(first).Should().BeFalse();

        var second = await PlayLand("Island", 1);
        var stale = () => OntoTheStack.CopyTriggeredMode(stack, first, game.Bob, game.Services.EventBus);
        stale.Should().Throw<InvalidOperationException>();
        stack.Contains(first).Should().BeFalse();
        second.Id.Should().NotBe(first.Id);
        var original = (TriggeredAbility)second.Object;
        original.RegisteredOriginal.Should().BeSameAs(((TriggeredAbility)first.Object).RegisteredOriginal);
        original.ReplayTriggerSlot.Should().NotBe(((TriggeredAbility)first.Object).ReplayTriggerSlot);

        var copy = OntoTheStack.CopyTriggeredMode(stack, second, game.Bob, game.Services.EventBus);
        copy.ModeOfEntry(copy.Id)!.Value.Choice.Should().Equal(1);
        await game.ResolveAsync();
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task CopyDuringResolutionReadsTheLowerEntryAndRejectsTheResolvingEntry()
    {
        using var game = NewGame(fourthSeat: true);
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Deal that much damage to each other opponent.", default, new EffectDef.DealDamage(
                DamagedPlayers.OpponentsExceptTriggeringPlayer, new QuantityDef.TriggeringCombatDamage())),
            Choice().Modes[1]));
        var frame = new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent), modes);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Combat Bearer", "{1}", 2, 2).WithAbility(frame).Build(), game.Alice));
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Bob, 3));
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(source, game.Carol, 7));
        }
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);

        var stack = game.Services.Stack;
        var entries = stack.TargetableEntries().OfType<StackEntry>().ToArray();
        entries.Select(entry => ((TriggeredAbility)entry.Object).TriggeringAmount).Should().Equal(3, 7);
        var copier = game.Players[3];
        var events = game.Services.EventBus;
        TriggeredAbility? copy = null;
        events.Subscribe<DamageDealtEvent>(hit =>
        {
            if (hit.Amount != 7 || copy is not null) return;
            var resolving = () => OntoTheStack.CopyTriggeredMode(stack, entries[1], copier, events);
            resolving.Should().Throw<InvalidOperationException>();
            copy = OntoTheStack.CopyTriggeredMode(stack, entries[0], copier, events);
        });

        await game.ResolveAsync();
        copy.Should().NotBeNull();
        copy!.TriggeringAmount.Should().Be(3);
        copy.TriggeringPlayer.Should().BeSameAs(game.Bob);
        game.Players.Select(player => player.LifeTotal).Should().Equal(17, 13, 14, 10);
    }

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 2)]
    public async Task AModeThatChangesTheSourceRequiresItsOriginalIncarnation(bool returned, int power)
    {
        using var game = NewGame();
        var modes = Choice();
        var pump = new ModeDef("This creature gets +2/+0 until end of turn.", default,
            EffectDef.Pump(new Affected.ThisObject(), new QuantityDef.Fixed(2), new QuantityDef.Fixed(0)));
        var source = PlaceSource(game, new EffectDef.Modal(1, 1, Seq.Of(pump, modes.Modes[1])));
        var trigger = source.Abilities.OfType<TriggeredAbility>().Single();
        game.Services.Triggers.EnqueuePending(trigger);
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);
        if (returned)
        {
            game.Leave(source, ZoneType.Hand);
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        }

        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        OntoTheStack.CopyTriggeredMode(stack, original, game.Bob, game.Services.EventBus);
        await game.ResolveAsync();
        source.GetEffectivePower().Should().Be(power);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyingAfterTheSourceTransformsKeepsTheAnnouncedTransformationStamp(bool modal)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Delver of Secrets");
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.TransformSelf(), new EffectDef.GainLife(QuantityDef.Of(3))));
        var frame = new TriggeredAbilityDef(new TriggerDef.DiesSelf(), modal
            ? new EffectDef.Modal(1, 1, Seq.Of(new ModeDef("Transform and gain life.", default, effect), Choice().Modes[1]))
            : effect);
        var trigger = frame.Build(source, game.Alice);
        var sourceObject = source.Ref;
        var announcedTransforms = source.MdfcState!.TransformCount;
        game.Services.Triggers.EnqueuePending(trigger);
        if (modal) game.Script(game.Alice).QueueMode(0);
        await Announce(game);
        source.MdfcState.Transform();
        source.MdfcState.TransformCount.Should().NotBe(announcedTransforms);
        source.Ref.Should().Be(sourceObject);

        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Bob, game.Services.EventBus);
        copy.SourceObject.Should().Be(sourceObject);
        await game.ResolveAsync();
        source.MdfcState.TransformCount.Should().Be(announcedTransforms + 1);
        Outcome(game.Bob).Should().Be((23, 0));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACopyAndItsOriginalKeepTheirIdentitiesAndControllersInNestedForks(bool supplied, bool fourthSeat)
    {
        using var game = NewGame(fourthSeat);
        var copier = game.Players[^1];
        var source = PlaceSource(game);
        game.Leave(source, ZoneType.Graveyard);
        game.Script(game.Alice).QueueMode(1);
        await Announce(game);
        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, copier, game.Services.EventBus);

        var fork = Fork(game.Game, supplied);
        var child = Fork(fork.Game, supplied);
        foreach (var state in new[] { fork, child })
        {
            state.State.IsComplete.Should().BeTrue();
            var entries = state.Game.Services.Stack.TargetableEntries().OfType<StackEntry>().ToArray();
            entries.Select(entry => entry.Id).Should().Equal(original.Id, copy.Id);
            entries.Select(entry => entry.Controller.Id).Should().Equal(game.Alice.Id, copier.Id);
            entries.Should().OnlyContain(entry => state.Game.Players.Contains(entry.Controller));
            var copied = (TriggeredAbility)entries[1].Object;
            copied.Source.Should().BeSameAs(state.State.CardMap[source.InstanceId]);
            copied.SourceObjectOf(copy.Id).Should().Be(copy.SourceObjectOf(copy.Id));
            copied.ReplayTriggerSlot.Should().Be(copy.ReplayTriggerSlot);
            copied.ModeOfEntry(copy.Id)!.Value.Choice.Should().Equal(1);
        }

        using (child.Driver.Open())
        {
            var ownStack = child.Game.Services.Stack;
            ownStack.Remove(ownStack.TargetableEntries().Single(entry => entry.Id == original.Id)).Should().BeTrue();
            await child.Driver.PriorityRoundAsync();
        }
        Outcome(child.State.PlayerFor(fork.State.PlayerFor(game.Alice))).Should().Be((20, 0));
        Outcome(child.State.PlayerFor(fork.State.PlayerFor(copier))).Should().Be((20, 1));
        fork.Game.Services.Stack.Count.Should().Be(2);
        stack.Count.Should().Be(2);
        Outcome(copier).Should().Be((20, 0));
    }

    [Fact]
    public async Task ACopyCanBeCopiedDuringPublicationWithoutConsumingAnUnrelatedWaitingFiring()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        game.Leave(source, ZoneType.Graveyard);
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);
        var stack = game.Services.Stack;
        var original = stack.TargetableEntries().OfType<StackEntry>().Single();

        var waiting = PlaceSource(game);
        game.Leave(waiting, ZoneType.Graveyard);
        game.Script(game.Alice).QueueMode(1);
        TriggeredAbility? second = null;
        var recopying = false;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(publication =>
        {
            if (recopying || publication.StackObject is not TriggeredAbility trigger || !ReferenceEquals(trigger.Source, source)) return;
            recopying = true;
            var published = new StackEntry(trigger, publication.EntryId!.Value);
            second = OntoTheStack.CopyTriggeredMode(stack, published, game.Carol, game.Services.EventBus);
            stack.Remove(original).Should().BeTrue();
        });

        var first = OntoTheStack.CopyTriggeredMode(stack, original, game.Bob, game.Services.EventBus);
        second.Should().NotBeNull();
        stack.GetAll().Should().Equal(first, second!);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        Outcome(game.Alice).Should().Be((20, 1));
        Outcome(game.Bob).Should().Be((23, 0));
        Outcome(game.Carol).Should().Be((23, 0));
    }

    [Fact]
    public async Task RefusesWaitingRemovedForeignAndOpaqueEntriesButCopiesAnOrdinaryTrigger()
    {
        using var game = NewGame();
        var source = PlaceSource(game);
        var trigger = source.Abilities.OfType<TriggeredAbility>().Single();
        var stack = game.Services.Stack;
        var events = game.Services.EventBus;
        game.Leave(source, ZoneType.Graveyard);
        var guessed = new StackEntry(trigger, trigger.Id);
        OntoTheStack.CanCopyTrigger(stack, guessed, game.Alice).Should().BeFalse();
        OntoTheStack.TryCopyTrigger(stack, guessed, game.Alice, events).Should().BeNull();
        var unannounced = () => OntoTheStack.CopyTriggeredMode(stack, guessed, game.Alice, events);
        unannounced.Should().Throw<InvalidOperationException>();
        game.Script(game.Alice).QueueMode(0);
        await Announce(game);
        var announced = stack.TargetableEntries().OfType<StackEntry>().Single();
        using (var other = new TestGame())
        {
            OntoTheStack.CanCopyTrigger(stack, announced, other.Alice).Should().BeFalse();
            var foreign = () => OntoTheStack.CopyTriggeredMode(stack, announced, other.Alice, events);
            foreign.Should().Throw<InvalidOperationException>();
        }
        stack.Remove(announced).Should().BeTrue();
        OntoTheStack.TryCopyTrigger(stack, announced, game.Alice, events).Should().BeNull();
        var removed = () => OntoTheStack.CopyTriggeredMode(stack, announced, game.Alice, events);
        removed.Should().Throw<InvalidOperationException>();

        var ordinary = new TriggeredAbilityDef(new TriggerDef.DiesSelf(),
            new EffectDef.GainLife(new QuantityDef.Fixed(1))).Build(source, game.Alice);
        var opaque = ReflexiveTrigger.Create(source, game.Alice, "Opaque action", []);
        game.Services.Triggers.EnqueuePending(ordinary);
        game.Services.Triggers.EnqueuePending(opaque);
        await Announce(game);
        var opaqueEntry = new StackEntry(opaque, opaque.Id);
        OntoTheStack.TryCopyTrigger(stack, opaqueEntry, game.Bob, events).Should().BeNull();
        var available = OntoTheStack.CopyableTriggerEntries(stack, game.Bob).Should().ContainSingle().Which;
        available.Object.Should().BeSameAs(ordinary);
        var copy = OntoTheStack.TryCopyTrigger(stack, available, game.Bob, events);
        copy.Should().NotBeNull();
        copy!.IsFiringOf(ordinary).Should().BeFalse();
        copy.ResolutionAbilityId.Should().Be(ordinary.ResolutionAbilityId);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(21);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyActsOnTheObjectNamedByTheEventAndIgnoresItsNextIncarnation(bool returns)
    {
        using var game = NewGame();
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
            new EffectDef.Destroy(new Affected.TriggeringPermanent()));
        var source = game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Enchantment("Entry Watcher", "").WithAbility(frame).Build(), game.Alice));
        var creature = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        await Announce(game);
        var stack = game.Services.Stack;
        var entry = stack.TargetableEntries().OfType<StackEntry>().Single();

        if (returns)
        {
            game.Leave(source, ZoneType.Graveyard);
            game.Leave(creature, ZoneType.Exile);
            await game.EnterAsync(game.Alice, creature);
        }
        OntoTheStack.TryCopyTrigger(stack, entry, game.Bob, game.Services.EventBus).Should().NotBeNull();
        stack.Remove(entry).Should().BeTrue();
        await game.ResolveAsync();

        creature.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyKeepsTheDividedSharesWhenAnEarlierTargetBlinks(bool retarget)
    {
        using var game = NewGame();
        var first = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var second = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        var replacement = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        game.Script(game.Alice).QueueTargets([first, second]);
        game.Script(game.Alice).QueueDamageDivision(3, 2);
        await game.EnterAsync(game.Alice, "Dragonlord Atarka");
        await Announce(game);

        var stack = game.Services.Stack;
        var entry = stack.TargetableEntries().OfType<StackEntry>().Single();
        var original = (TriggeredAbility)entry.Object;
        var shares = original.ChosenDamageDivision!;
        original.SetChosenDamageDivision([shares[0], shares[1] with { TargetSlotPosition = 0 }]);
        OntoTheStack.CanCopyTrigger(stack, entry, game.Bob).Should().BeFalse();
        original.SetChosenDamageDivision(shares);

        game.Leave(first, ZoneType.Exile);
        await game.EnterAsync(game.Bob, first);
        var targeted = game.Record<TargetsChosenEvent>();
        var script = game.Script(game.Bob);
        script.QueueTargets([replacement]);
        script.QueueTargets([]);
        var copy = await OntoTheStack.TryCopyTriggerAsync(stack, entry, game.Bob, game.Services.EventBus,
            game.Context(), retarget ? AgentDecisions.Of(script) : null);
        copy.Should().NotBeNull();
        original.ChosenDamageDivision.Should().BeSameAs(shares);
        targeted.SelectMany(e => e.Targets).OfType<Target>().Select(t => t.TargetObject)
            .Should().BeEquivalentTo(retarget ? new[] { replacement, second } : [second]);

        stack.Remove(entry).Should().BeTrue();
        await game.ResolveAsync();
        first.MarkedDamage.Should().Be(0);
        second.MarkedDamage.Should().Be(2);
        replacement.MarkedDamage.Should().Be(retarget ? 3 : 0);
    }

    private static TestGame NewGame(bool fourthSeat = false) => new(new(Deck: ["Forest", "Forest"]), new(Deck: ["Island", "Island"]),
        carol: new(Deck: ["Swamp", "Swamp"]), dave: fourthSeat ? new(Deck: ["Mountain", "Mountain"]) : null);

    private static EffectDef.Modal Choice() => new(1, 1, Seq.Of(
        new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
        new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));

    private static Permanent PlaceCombatSource(TestGame game)
    {
        var modes = new EffectDef.Modal(1, 1, Seq.Of(Choice().Modes[0],
            new ModeDef("Destroy target artifact that opponent controls.",
                Seq.Of(TargetSpec.ArtifactThatOpponentControls), new EffectDef.Destroy(new Affected.Target(0))),
            Choice().Modes[1]));
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Combat Bearer", "{1}", 2, 2)
                .WithAbility(new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.AnOpponent), modes))
                .Build(), game.Alice));
    }

    private static ModeDef DestroyArtifact(TargetSpec spec) =>
        new($"Destroy {spec.Description}.", Seq.Of(spec), new EffectDef.Destroy(new Affected.Target(0)));

    private static Task<Permanent> EnterWithModes(TestGame game, EffectDef.Modal modes) =>
        game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Entry Bearer", "{1}", 2, 2)
                .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), modes)).Build(), game.Alice));

    private static Permanent PlaceSource(TestGame game, EffectDef.Modal? mode = null) => game.Place(game.Alice,
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bearer", "{1}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), mode ?? Choice())).Build(), game.Alice));

    private static Task<bool> Announce(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
        game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());

    private static (int Life, int Hand) Outcome(Player player) => (player.LifeTotal, player.Zones.Hand.Count);

    private static (int Life, int Hand) Expected(int mode, int resolutions) =>
        mode == 0 ? (20 + 3 * resolutions, 0) : (20, resolutions);

    private static SandboxGame Fork(Majik.Core.Game.Game game, bool supplied) => SandboxGame.From(game.Players, new GameRandom(1),
        _ => new ScriptedAgent { PlainAnswers = true },
        supplied ? game.Services.Stack : null, game.Services.TurnState, game.Services.Cards);
}
