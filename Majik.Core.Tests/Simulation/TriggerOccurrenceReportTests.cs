using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Moq;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 2 of 7 — a triggered ability a copy of the game cannot carry is reported, on every route
/// it can be lost by: waiting for the stack, being put on it, on it, resolving. The copy plays on
/// without it, as it always did; what changed is that nothing is lost without a report, and a copy
/// made from a supplied stack is not driven while it is incomplete (CR 603.3, 603.3b, 608.2).
/// </summary>
[Trait("NotAGuard", "behaviour of the copy in real games; asserts nothing about the tree")]
public sealed class TriggerOccurrenceReportTests
{
    private static TestGame Table() => new(carol: new());

    private static SandboxGame Copy(TestGame live, bool supplied, IEnumerable<Player>? seats = null) =>
        SandboxGame.From([.. seats ?? live.Players], new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? live.Services.Stack : null, supplied ? live.Services.TurnState : null, EmbeddedCardRepository.Shared);

    /// <summary>A copy of a copy, the way the search copies one.</summary>
    private static SandboxGame ForkOf(SandboxGame copy, bool supplied, IEnumerable<Player>? seats = null) =>
        SandboxGame.From([.. seats ?? copy.Game.Players], new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? copy.State.Stack : null, supplied ? copy.Game.Services.TurnState : null, EmbeddedCardRepository.Shared);

    private static string Fingerprint(TestGame live) =>
        StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount, includeStackIdentity: true);

    /// <summary>A token Doomed Traveler of <paramref name="owner"/> dies: its trigger waits (CR 603.10a, 111.7).
    /// Its death trigger has no program a copy can build.</summary>
    private static ITriggeredAbility Die(TestGame live, Player owner)
    {
        var traveler = (Permanent)live.Place(owner, "Doomed Traveler");
        traveler.MarkAsToken();
        live.Leave(traveler, ZoneType.Graveyard);
        live.CheckStateBasedActions();
        return live.Services.Triggers.WaitingOrDelayed.Last();
    }

    private static int Spirits(Player player) => player.Zones.Battlefield.GetCards().Count(card => card.Name == "Spirit");

    private static TriggerOccurrenceIssue Waiting(int ordinal, ITriggeredAbility firing,
        StackCopyReason reasons = StackCopyReason.UnsupportedTrigger) =>
        new(TriggerOccurrenceLocation.Waiting, ordinal, firing.Id, null, reasons);

    /// <summary>The speed trigger an opponent losing life makes (CR 702.179a): an inherent rules trigger, which a copy
    /// carries as it is.</summary>
    private static void SpeedFiring(TestGame live)
    {
        live.SetTurn(live.Alice);
        SpeedRules.Change(live.Alice, 1);
        live.Bob.LoseLife(1);
    }

    [Theory] // CR 603.3, 603.10a — a firing waiting for the stack that no program carries is reported, not dropped.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnsupportedWaitingFiringIsReportedOnEitherRoute(bool supplied)
    {
        using var live = Table();
        var firing = Die(live, live.Carol);
        var before = Fingerprint(live);

        var copy = Copy(live, supplied);

        copy.Game.Services.Triggers.PendingCount.Should().Be(0);
        copy.State.OccurrenceIssues.Should().Equal(Waiting(0, firing));
        copy.State.StackCopyIssues.Should().BeEmpty();
        copy.State.IsComplete.Should().BeFalse();
        if (supplied)
        {
            // A copy made from a supplied stack is the caller's to rely on: it is refused (#5533).
            var refused = Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
            refused.Occurrences.Should().Equal(Waiting(0, firing));
            await Assert.ThrowsAsync<IncompleteStackCopyException>(() =>
                copy.ResumeAsync(PhaseStateType.PreCombatMain, copy.Game.Players[0], 1, 1));
        }
        else
        {
            // The bot's search plays on, and reads the report before it does.
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            Spirits(copy.State.PlayerFor(live.Carol)).Should().Be(0);
        }

        Fingerprint(live).Should().Be(before);
        await live.ResolveAsync();
        Spirits(live.Carol).Should().Be(1);
    }

    [Theory] // CR 603.3a, 113.7a — a stacked one is reported by its entry, even when the copy has no view of a stack.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnsupportedStackedFiringIsReportedOnEitherRoute(bool supplied)
    {
        using var live = Table();
        Die(live, live.Carol);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var entry = live.Services.Stack.TopEntryId!.Value;
        var before = Fingerprint(live);

        var copy = Copy(live, supplied);

        copy.Game.Services.Stack.Count.Should().Be(0);
        copy.State.StackCopyIssues.Should().Equal(
            new StackCopyIssue(0, entry, StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger));
        copy.State.IncompleteStackEntryCount.Should().Be(1);
        copy.State.OccurrenceIssues.Should().BeEmpty();
        copy.State.IsComplete.Should().BeFalse();
        // The view of the caller's stack is there only when the caller supplied one.
        (copy.State.Stack is not null).Should().Be(supplied);
        if (supplied) Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
        else using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        Fingerprint(live).Should().Be(before);
        await live.ResolveAsync();
        Spirits(live.Carol).Should().Be(1);
    }

    [Theory] // Every entry keeps its place and its id: carried, restored or reported, in the order of the stack.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMixedStackKeepsEveryEntrysPlaceAndIdentity(bool supplied)
    {
        using var live = Table();
        live.SetTurn(live.Alice);
        var bolt = live.Place(live.Alice, "Lightning Bolt", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, bolt, live.Bob)).Should().BeTrue();
        SpeedFiring(live);
        Die(live, live.Carol);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var entries = live.Services.Stack.GetAll();
        var ids = live.Services.Stack.GetEntryIds();
        entries.Count.Should().Be(3);

        var copy = Copy(live, supplied);

        // The spell is restored only when its stack was supplied (it has its program); the rules trigger is
        // carried on both routes; the death trigger on neither.
        List<StackCopyIssue> expected = [];
        for (var i = 0; i < entries.Count; i++)
        {
            var (kind, reasons) = entries[i] switch
            {
                Majik.Core.Spells.Spell => (StackCopyKind.Spell, StackCopyReason.UnsupportedType),
                TriggeredAbility { Program: TriggerProgram.RuleProgram } => (StackCopyKind.Trigger, StackCopyReason.None),
                _ => (StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger),
            };
            if (kind == StackCopyKind.Spell && supplied) reasons = StackCopyReason.None;
            if (reasons != StackCopyReason.None) expected.Add(new(i, ids[i], kind, reasons));
        }
        expected.Should().Contain(issue => issue.Kind == StackCopyKind.Trigger);
        copy.State.StackCopyIssues.Should().Equal(expected);
        // What was carried is on the copy's stack with the entry id it had.
        var carried = ids.Where(id => expected.All(issue => issue.EntryId != id)).ToArray();
        copy.Game.Services.Stack.GetEntryIds().Should().Equal(carried);
        copy.State.OccurrenceIssues.Should().BeEmpty();
    }

    [Theory] // A copy of a copy keeps what the copy lost, each once, at its place (CR 603.3b); what it carried it carries again.
    [InlineData(true)]
    [InlineData(false)]
    public void AChildOfACopyKeepsWhatItsParentLost(bool supplied)
    {
        using var live = Table();
        var first = Die(live, live.Alice);
        SpeedFiring(live);
        var second = Die(live, live.Carol);
        live.Services.Triggers.PendingCount.Should().Be(3);

        var root = Copy(live, supplied);
        root.State.OccurrenceIssues.Should().Equal(Waiting(0, first), Waiting(2, second));
        root.Game.Services.Triggers.PendingCount.Should().Be(1);

        var child = ForkOf(root, supplied);
        var grandchild = ForkOf(child, supplied);

        foreach (var copy in new[] { child, grandchild })
        {
            copy.State.OccurrenceIssues.Should().Equal(Waiting(0, first), Waiting(2, second));
            copy.Game.Services.Triggers.PendingCount.Should().Be(1);
        }
        // A sibling is not changed by them.
        Copy(live, supplied).State.OccurrenceIssues.Should().Equal(Waiting(0, first), Waiting(2, second));
    }

    [Theory] // A failure the copy finds itself is merged at its place among the ones it inherits, never moved or doubled.
    [InlineData(true)]
    [InlineData(false)]
    public void AFailureOfItsOwnIsMergedAtItsPlaceAmongTheInheritedOnes(bool supplied)
    {
        using var live = Table();
        var first = Die(live, live.Alice);
        SpeedFiring(live);
        var second = Die(live, live.Carol);
        var root = Copy(live, supplied);
        var speed = root.Game.Services.Triggers.WaitingOrDelayed.Single();

        // A search that seats only Bob and Carol has no seat for Alice's speed firing: no live player
        // takes its place (CR 113.7a). The search plays two seats of a larger game (#4784).
        var narrowed = ForkOf(root, supplied, root.Game.Players.Where(p => p.Name != live.Alice.Name));

        narrowed.Game.Services.Triggers.PendingCount.Should().Be(0);
        narrowed.State.OccurrenceIssues.Should().Equal(
            Waiting(0, first),
            Waiting(1, speed, StackCopyReason.UnmappedOperand),
            Waiting(2, second));
    }

    [Theory] // A rules trigger whose controller is not in the copy was carried with the live player: now it is reported.
    [InlineData(true)]
    [InlineData(false)]
    public void ARulesTriggerOfASeatTheCopyLacksIsReportedNotCarriedWithTheLivePlayer(bool supplied)
    {
        using var live = Table();
        SpeedFiring(live);
        var speed = live.Services.Triggers.WaitingOrDelayed.Single();

        var copy = Copy(live, supplied, live.Players.Where(p => p != live.Alice));

        copy.Game.Services.Triggers.PendingCount.Should().Be(0);
        copy.State.OccurrenceIssues.Should().Equal(Waiting(0, speed, StackCopyReason.UnmappedOperand));
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var entry = live.Services.Stack.TopEntryId!.Value;

        var stacked = Copy(live, supplied, live.Players.Where(p => p != live.Alice));

        stacked.Game.Services.Stack.Count.Should().Be(0);
        stacked.State.StackCopyIssues.Should().Equal(
            new StackCopyIssue(0, entry, StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
    }

    [Theory] // CR 603.3b — a copy made while the triggers of several players are being put on the stack.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyMadeWhileTriggersAreBeingPutOnTheStackReportsTheOperationOnce(bool supplied)
    {
        using var live = Table();
        var alices = Die(live, live.Alice);
        var carols = Die(live, live.Carol);
        SandboxGame? copy = null;
        ITriggeredAbility? onStack = null;
        live.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (copy is not null) return;
            onStack = (ITriggeredAbility)added.StackObject;
            copy = Copy(live, supplied);
        });

        await live.ResolveAsync();

        var made = Assert.IsType<SandboxGame>(copy);
        var other = ReferenceEquals(onStack, alices) ? carols : alices;
        // The one on the stack is a stack entry; the other has not been put there, and the operation is one.
        made.State.StackCopyIssues.Should().ContainSingle().Which.Should().Match<StackCopyIssue>(issue =>
            issue.Kind == StackCopyKind.Trigger && issue.Reasons == StackCopyReason.UnsupportedTrigger
            && issue.EntryId == onStack!.Id);
        var open = made.State.OccurrenceIssues.Should().ContainSingle().Which;
        (open.Location, open.FiringId, open.EntryId, open.Reasons).Should().Be(
            (TriggerOccurrenceLocation.Announcing, other.Id, null, StackCopyReason.SuspendedOperation));
        made.State.IsComplete.Should().BeFalse();
        if (supplied) Assert.Throws<IncompleteStackCopyException>(() => made.Driver);
        else GC.KeepAlive(made.Driver);

        // A copy of it keeps the report, once.
        var child = ForkOf(made, supplied);
        child.State.OccurrenceIssues.Should().Equal(made.State.OccurrenceIssues);
        child.State.StackCopyIssues.Should().Equal(made.State.StackCopyIssues);
        // Only the live game finished the operation.
        Spirits(live.Alice).Should().Be(1);
        Spirits(live.Carol).Should().Be(1);
    }

    [Theory] // CR 603.3b — an earlier entry of the same object does not finish the next occurrence.
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAnnouncementCursorCountsOccurrencesEvenOfTheSameObject(bool synchronous)
    {
        using var live = Table();
        var firing = Die(live, live.Alice);
        live.Services.Triggers.EnqueuePending(firing);
        var copies = new List<SandboxGame>();
        live.Services.EventBus.Subscribe<StackObjectAddedEvent>(_ => copies.Add(Copy(live, supplied: true)));

        if (synchronous) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        else await live.ResolveAsync();

        copies.Should().HaveCount(2);
        copies[0].State.StackCopyIssues.Should().ContainSingle();
        copies[0].State.OccurrenceIssues.Should().Equal(new TriggerOccurrenceIssue(
            TriggerOccurrenceLocation.Announcing, 1, firing.Id, null, StackCopyReason.SuspendedOperation));
        copies[1].State.StackCopyIssues.Select(issue => issue.EntryId).Should().OnlyHaveUniqueItems().And.HaveCount(2);
        copies[1].State.OccurrenceIssues.Should().BeEmpty();
    }

    [Theory] // CR 725.2 — the initiative holder is seated in the copy, the attacking player is not.
    [InlineData(true)]
    [InlineData(false)]
    public void ATakeoverCannotGiveTheInitiativeToALivePlayerMissingFromTheCopy(bool supplied)
    {
        using var live = Table();
        var attacker = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        live.Game.TakeInitiative(live.Bob).Should().BeTrue();
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        live.Services.Triggers.EvaluateTriggers(new CreaturesHitPlayer(live.Alice, live.Bob, [attacker]));
        var takeover = live.Services.Triggers.WaitingOrDelayed.Single();
        var seats = new[] { live.Bob, live.Carol };

        var waiting = Copy(live, supplied, seats);
        waiting.State.OccurrenceIssues.Should().Equal(Waiting(0, takeover, StackCopyReason.UnmappedOperand));
        waiting.Game.Services.Triggers.PendingCount.Should().Be(0);

        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var stacked = Copy(live, supplied, seats);
        stacked.State.StackCopyIssues.Should().Equal(new StackCopyIssue(
            1, live.Services.Stack.TopEntryId!.Value, StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
        stacked.Game.Services.Stack.Count.Should().Be(1);
    }

    [Theory] // Reusing a registration's id in an incomplete game is a new occurrence.
    [InlineData(false)]
    [InlineData(true)]
    public void ASecondFiringWithTheSameIdDoesNotEraseAnInheritedOmission(bool supplied)
    {
        using var live = Table();
        var traveler = (Permanent)live.Place(live.Alice, "Doomed Traveler");
        var firing = traveler.Abilities.OfType<TriggeredAbility>().Single();
        live.Services.Triggers.EnqueuePending(firing);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var parent = Copy(live, supplied);
        var local = ((Permanent)parent.State.CardMap[traveler.InstanceId]).Abilities.OfType<TriggeredAbility>().Single();
        parent.Game.Services.Triggers.EnqueuePending(local);
        parent.Game.Services.Triggers.PutPendingTriggersOnStack(parent.Game.Players[0]);
        parent.Game.Services.Stack.TopEntryId.Should().Be(firing.Id);

        var child = ForkOf(parent, supplied);
        var first = parent.State.StackCopyIssues.Single();
        child.State.StackCopyIssues.Should().Equal(first, first with { SourceOrdinal = 1 });
        ForkOf(child, supplied).State.StackCopyIssues.Should().Equal(child.State.StackCopyIssues);
    }

    [Fact]
    public void NestedAnnouncementsKeepSeparateCursors()
    {
        using var live = Table();
        var first = Die(live, live.Alice);
        var second = Die(live, live.Alice);
        SandboxGame? nested = null;
        ITriggeredAbility? last = null;
        live.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (ReferenceEquals(added.StackObject, first))
            {
                Die(live, live.Bob);
                last = Die(live, live.Carol);
                live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
            }
            else if (last is not null && nested is null) nested = Copy(live, supplied: true);
        });
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        nested.Should().NotBeNull();
        nested!.State.OccurrenceIssues.Select(issue => issue.FiringId).Should().Equal(last!.Id, second.Id);
        Copy(live, supplied: true).State.OccurrenceIssues.Should().BeEmpty();
    }

    [Fact] // CR 603.3b, 603.3d — the chosen order can differ from the waiting order.
    public async Task ACopyDuringOrderingAndTargetingNamesTheNextOccurrenceOnly()
    {
        using var live = Table();
        var source = live.Place(live.Alice, "Grizzly Bears");
        var targeted = new Majik.Core.Definitions.TriggeredAbilityDef(new Majik.Core.Definitions.TriggerDef.DiesSelf(),
            new Majik.Core.Definitions.EffectDef.Draw(new Majik.Core.Definitions.QuantityDef.Fixed(1)),
            Majik.Core.Definitions.Seq.Of(Majik.Core.Targeting.TargetSpec.Player())).Build(source, live.Alice);
        live.Services.Triggers.EnqueuePending(targeted);
        var first = Die(live, live.Alice);
        SandboxGame? ordering = null, targeting = null;
        var agent = new Mock<IPlayerAgent>();
        agent.Setup(a => a.OrderTriggersAsync(It.IsAny<GameContext>(), It.IsAny<IReadOnlyList<ITriggeredAbility>>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => ordering = Copy(live, supplied: true))
            .ReturnsAsync(new ITriggeredAbility[] { first, targeted });
        agent.Setup(a => a.ChooseTargetsAsync(It.IsAny<GameContext>(), It.IsAny<TargetRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => targeting = Copy(live, supplied: true))
            .ReturnsAsync(new object[] { live.Bob });

        await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
            new Dictionary<Player, IPlayerAgent> { [live.Alice] = agent.Object }, live.Context());

        var open = new TriggerOccurrenceIssue(TriggerOccurrenceLocation.Announcing, 0, targeted.Id, null,
            StackCopyReason.SuspendedOperation);
        ordering!.State.OccurrenceIssues.Should().Equal(open);
        ordering.State.StackCopyIssues.Should().BeEmpty();
        targeting!.State.OccurrenceIssues.Should().Equal(open with { SourceOrdinal = 1 });
        targeting.State.StackCopyIssues.Should().ContainSingle().Which.EntryId.Should().Be(first.Id);
        foreach (var supplied in new[] { false, true })
        {
            var narrowed = Copy(live, supplied, [live.Alice, live.Carol]);
            narrowed.State.StackCopyIssues.Should().Contain(new StackCopyIssue(
                1, targeted.Id, StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
            narrowed.Game.Services.Stack.Count.Should().Be(0);
        }
    }

    [Fact] // CR 732.1, 702.179d: undone in the copy, the firing gives its once-each-turn use back there.
    public void ACarriedSpeedFiringCanBeUndoneInTheCopyAlone()
    {
        using var live = Table();
        live.Alice.LastSpeedTriggerTurn = -5;
        SpeedFiring(live);
        var used = live.Alice.LastSpeedTriggerTurn;
        used.Should().NotBe(-5);
        var copy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent());
        var triggers = copy.Game.Services.Triggers;

        triggers.Withdraw(triggers.QueuedSince(0));

        copy.State.PlayerFor(live.Alice).LastSpeedTriggerTurn.Should().Be(-5);
        live.Alice.LastSpeedTriggerTurn.Should().Be(used);
        live.Services.Triggers.PendingCount.Should().Be(1);
    }

    [Fact] // CR 608.2h: what the spell a firing names was aimed at stays known while the firing can ask.
    public async Task AFiringHoldsTheObjectsOfTheStackObjectsItNames()
    {
        using var live = Table();
        var bears = live.Place(live.Bob, "Grizzly Bears");
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, bears)).Should().BeTrue();
        var spell = (Majik.Core.Spells.Spell)live.Services.Stack.Top!;
        var source = live.Place(live.Carol, "Grizzly Bears");
        var storm = new TriggeredAbility(source, live.Carol, ThisLeavesTheBattlefield.Dies);
        var ward = new TriggeredAbility(source, live.Carol, ThisLeavesTheBattlefield.Dies);
        var targeting = (TriggeredAbility)Die(live, live.Bob);
        var traveler = targeting.SourceObject!.Value;
        live.Services.Stack.Push(targeting);
        var entry = live.Services.Stack.TopEntryId!.Value;

        storm.RestoreFiring(storm.Firing with { CastSpell = spell });
        ward.RestoreFiring(ward.Firing with { TargetingEntry = new Majik.Core.Stack.StackEntry(targeting, entry) });

        ((IHoldsObjects)storm).HeldObjects.Should().Contain([spell.SourceObject!.Value, bears.Ref]);
        ((IHoldsObjects)ward).HeldObjects.Should().Contain(traveler);
    }

    [Fact]
    public void AProgramWhoseSourceIsNoPermanentIsReportedAndNotBuilt()
    {
        using var live = Table();
        var shock = live.Place(live.Alice, "Shock", ZoneType.Graveyard);
        var firing = new TriggeredAbility(shock, live.Alice, ThisLeavesTheBattlefield.Dies)
        {
            Program = TriggerProgram.OfText(TextWhen.DiesSelf, "you gain 3 life."),
        };
        live.Services.Triggers.EnqueuePending(firing);

        var copy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent());

        copy.State.OccurrenceIssues.Should().Equal(new TriggerOccurrenceIssue(
            TriggerOccurrenceLocation.Waiting, 0, firing.Id, null, StackCopyReason.UnmappedOperand));
        copy.Game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Theory] // An operand this program never produced is still refused.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnboundStackOperandIsReportedEvenWhenItsSpellWasSelected(bool castSpell)
    {
        using var live = Table();
        var wings = (Permanent)live.Place(live.Alice, "Wings of the Guard");
        var bolt = live.Place(live.Alice, "Lightning Bolt", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, bolt, live.Bob)).Should().BeTrue();
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(live.Services.Stack.Top);
        // Exercise the binder boundary directly. Melee itself never stamps a stack operand.
        var firing = Melee.Build(wings, live.Alice);
        firing.RestoreFiring(castSpell ? firing.Firing with { CastSpell = spell }
            : firing.Firing with { TargetingEntry = spell });
        live.Services.Triggers.EnqueuePending(firing);
        foreach (var supplied in new[] { false, true })
        {
            var waiting = Copy(live, supplied);
            waiting.State.OccurrenceIssues.Should().Equal(Waiting(0, firing, StackCopyReason.UnmappedOperand));
            waiting.Game.Services.Triggers.PendingCount.Should().Be(0);
        }

        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        foreach (var supplied in new[] { false, true })
        {
            var stacked = Copy(live, supplied);
            stacked.State.StackCopyIssues.Should().Contain(new StackCopyIssue(
                1, firing.Id, StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
            stacked.Game.Services.Stack.Count.Should().Be(supplied ? 1 : 0);
        }
    }

    [Theory] // CR 608.2 — a trigger that is resolving and has asked for a choice cannot be resumed in a copy.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyMadeWhileATriggerResolvesReportsItAndItsChildKeepsTheReport(bool supplied)
    {
        using var live = Table();
        var buried = live.Players.Select(seat => live.Place(seat, "Colossal Dreadmaw", ZoneType.Graveyard)).ToArray();
        var outburst = live.Place(live.Alice, "Violent Outburst", ZoneType.Hand);
        live.Place(live.Alice, "Living End", ZoneType.Library);
        live.AddMana(live.Alice, "1RG");
        live.Script(live.Alice).QueueYesNo(true);
        SandboxGame? copy = null;
        SandboxGame? empty = null, detached = null;
        Guid? resolving = null;
        var liveEntries = -1;
        live.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (copy is not null || cast.Spell is not Majik.Core.Spells.Spell spell || spell.Card.Name != "Living End") return;
            resolving = live.Services.Stack.CurrentlyResolvingEntryId;
            liveEntries = live.Services.Stack.Count;
            copy = Copy(live, supplied);
            empty = SandboxGame.From(live.Players, new GameRandom(2), _ => new ScriptedAgent(),
                GameBuilder.BuildDetached().Services.Stack);
            detached = SandboxGame.From([live.Alice.CloneEmpty(), live.Bob.CloneEmpty()], new GameRandom(3),
                _ => new ScriptedAgent(), live.Services.Stack);
        });
        (await live.CastAsync(live.Alice, outburst)).Should().BeTrue();
        await live.ResolveAsync();
        foreach (var card in buried) card.Zone.Should().Be(ZoneType.Battlefield);

        var made = Assert.IsType<SandboxGame>(copy);
        resolving.Should().NotBeNull();
        var open = made.State.OccurrenceIssues.Should().ContainSingle().Which;
        (open.Location, open.EntryId, open.Reasons, open.SourceOrdinal).Should().Be(
            (TriggerOccurrenceLocation.Resolving, resolving, StackCopyReason.SuspendedOperation, liveEntries));
        empty!.State.StackCopyIssues.Should().BeEmpty();
        empty.State.OccurrenceIssues.Should().Equal(open);
        detached!.State.OccurrenceIssues.Should().Equal(open);
        Assert.Throws<IncompleteStackCopyException>(() => empty.Driver);
        liveEntries.Should().BeGreaterThan(0, "it was taken off the top of the stack: its place is above what was left");
        ForkOf(made, supplied).State.OccurrenceIssues.Should().Equal(made.State.OccurrenceIssues);
    }

    [Fact] // CR 405, 608: a caller's empty stack is the stack; waiting firings are not on it and are reported.
    public void AnExplicitEmptyStackIsAuthoritativeAndWaitingFiringsAreStillReported()
    {
        using var live = Table();
        var stacked = Die(live, live.Alice);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var waiting = Die(live, live.Carol);
        var empty = GameBuilder.BuildDetached().Services.Stack;

        var copy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent(), empty);

        copy.State.Stack.Should().BeSameAs(copy.Game.Services.Stack);
        copy.Game.Services.Stack.Count.Should().Be(0);
        copy.State.StackCopyIssues.Should().BeEmpty("the caller said what the stack is");
        copy.State.OccurrenceIssues.Should().Equal(Waiting(0, waiting));
        stacked.Id.Should().NotBe(waiting.Id);
    }

    [Theory] // CR 603.7 — a delayed trigger that has triggered is an occurrence like any other.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingDelayedTriggerIsReported(bool supplied)
    {
        using var live = Table();
        var bear = live.Place(live.Bob, "Grizzly Bears");
        var spell = live.Place(live.Alice, "Otherworldly Journey", ZoneType.Hand);
        live.AddMana(live.Alice, "1W");
        (await live.CastAsync(live.Alice, spell, bear)).Should().BeTrue();
        await live.ResolveAsync();
        live.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.End, live.Alice));
        live.Services.Triggers.PendingCount.Should().Be(1);
        var delayed = live.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Single();

        var copy = Copy(live, supplied);

        copy.State.OccurrenceIssues.Should().Equal(Waiting(0, delayed));
    }

    [Theory] // The usual copy has nothing to report, and holds no report object.
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyOfAGameWithNothingWaitingReportsNothing(bool supplied)
    {
        using var live = Table();
        live.Place(live.Alice, "Grizzly Bears");

        var copy = Copy(live, supplied);

        copy.State.IsComplete.Should().BeTrue();
        copy.State.OccurrenceIssues.IsEmpty.Should().BeTrue();
        copy.State.StackCopyIssues.IsEmpty.Should().BeTrue();
        copy.Driver.Should().NotBeNull();
    }
}
