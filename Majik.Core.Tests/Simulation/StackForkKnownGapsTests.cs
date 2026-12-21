using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

public sealed class StackForkKnownGapsTests
{
    [Fact]
    public async Task TwoWolfRunActivations_HaveDistinctOmittedOccurrences()
    {
        using var live = new TestGame(carol: new());
        var bear = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        var otherBear = (Permanent)live.Place(live.Carol, "Grizzly Bears");
        await ActivateWolfRun(live, bear, 2);
        await ActivateWolfRun(live, otherBear, 1);
        live.Services.Stack.GetEntryIds().Distinct().Should().HaveCount(2);

        var expected = live.Services.Stack.GetEntryIds().Select((id, ordinal) =>
            new StackCopyIssue(ordinal, id, StackCopyKind.Activation, StackCopyReason.UnsupportedActivation));
        await ObserveForksAsync(live, copy =>
        {
            copy.State.StackCopyIssues.Should().Equal(expected);
            copy.State.IncompleteStackEntryCount.Should().Be(2);
            copy.Game.Services.Stack.Count.Should().Be(0);
            Pump(copy.Game, bear).Should().Be((2, false));
            Pump(copy.Game, otherBear).Should().Be((2, false));
        });

        await live.ResolveAsync();
        Pump(live.Game, bear).Should().Be((4, true)); // CR 602, 613, 702.19
        Pump(live.Game, otherBear).Should().Be((3, true));
        live.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DepartedTravelerToken_PendingOrStacked_KnownGap5533(bool onStack)
    {
        using var live = new TestGame(carol: new());
        // The registered definition now carries this firing. Exercise the legacy opaque trigger explicitly.
        var traveler = (Permanent)live.Place(live.Carol, DoomedTravelerFactory.Create(live.Carol));
        traveler.MarkAsToken();
        live.Leave(traveler, ZoneType.Graveyard);
        live.CheckStateBasedActions();
        live.Carol.Zones.Graveyard.GetCards().Should().NotContain(traveler);
        live.Services.Triggers.PendingCount.Should().Be(1);
        var firing = live.Services.Triggers.WaitingOrDelayed.Single();
        if (onStack) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var entry = onStack ? live.Services.Stack.TopEntryId : null;

        await ObserveForksAsync(live, copy =>
        {
            copy.Game.Services.Triggers.PendingCount.Should().Be(0);
            copy.Game.Services.Stack.Count.Should().Be(0);
            Spirits(copy.Game.Players[2]).Should().Be(0);
            // Not carried, and not silently: the copy says which firing it lacks and refuses to be
            // driven (#6048). The program that carries it is a later pull request of #6048.
            copy.State.IsComplete.Should().BeFalse();
            if (onStack)
            {
                copy.State.StackCopyIssues.Should().Equal(
                    new StackCopyIssue(0, entry!.Value, StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger));
                copy.State.OccurrenceIssues.Should().BeEmpty();
            }
            else
            {
                copy.State.StackCopyIssues.Should().BeEmpty();
                copy.State.OccurrenceIssues.Should().Equal(new TriggerOccurrenceIssue(
                    TriggerOccurrenceLocation.Waiting, 0, firing.Id, null, StackCopyReason.UnsupportedTrigger));
            }
        });

        await live.ResolveAsync();
        Spirits(live.Carol).Should().Be(1); // CR 111.7, 603.3a, 603.10a
        Spirits(live.Alice).Should().Be(0);
        Spirits(live.Bob).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InherentSpeedFiring_CarriesOnceAndHonorsExplicitEmptySelection(bool stacked)
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        SpeedRules.Change(live.Alice, 1);
        live.Bob.LoseLife(1);
        live.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        var explicitCopy = Fork(live.Game);
        var implicitCopy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
        var empty = GameBuilder.BuildDetached().Services.Stack;
        var emptyCopy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent(), empty);
        implicitCopy.State.Stack.Should().BeNull();
        emptyCopy.State.Stack.Should().BeSameAs(emptyCopy.Game.Services.Stack);
        emptyCopy.Game.Services.Stack.Count.Should().Be(0);
        emptyCopy.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
        explicitCopy.State.StackCopyIssues.Should().BeEmpty();
        foreach (var copy in new[] { explicitCopy, implicitCopy })
        {
            copy.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
            copy.Game.Services.Stack.GetEntryIds().Should().Equal(live.Services.Stack.GetEntryIds());
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            copy.State.PlayerFor(live.Alice).Speed.Should().Be(2);
            copy.Game.Services.Stack.Count.Should().Be(0);
            copy.Game.Services.Triggers.PendingCount.Should().Be(0);
        }
        live.Alice.Speed.Should().Be(1);
    }

    [Fact]
    public async Task CascadedLivingEnd_ReturnsEachSeatsCreaturesInTheFork()
    {
        using var live = new TestGame(carol: new());
        var buried = live.Players.Select(seat => live.Place(seat, "Colossal Dreadmaw", ZoneType.Graveyard)).ToArray();
        var living = live.Players.Select(seat => live.Place(seat, "Grizzly Bears")).ToArray();
        var outburst = live.Place(live.Alice, "Violent Outburst", ZoneType.Hand);
        var livingEnd = live.Place(live.Alice, "Living End", ZoneType.Library);
        live.AddMana(live.Alice, "1RG");
        live.Script(live.Alice).QueueYesNo(true);

        SandboxGame? fork = null;
        IReadOnlyList<Guid>? ids = null;
        live.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell is not Spell spell || !ReferenceEquals(spell.Card, livingEnd)) return;
            spell.WasFreeCast.Should().BeTrue();
            live.Services.Stack.Count.Should().Be(2);
            ids = live.Services.Stack.GetEntryIds();
            fork = Fork(live.Game);
        });
        (await live.CastAsync(live.Alice, outburst)).Should().BeTrue();
        await live.ResolveAsync();
        foreach (var card in buried) card.Zone.Should().Be(ZoneType.Battlefield);
        foreach (var card in living) card.Zone.Should().Be(ZoneType.Graveyard);

        // CR 702.85a, 608.2c: fork after the free cast and before its three clauses.
        var copy = Assert.IsType<SandboxGame>(fork);
        copy.State.StackCopyIssues.Should().BeEmpty();
        // The cascade trigger was resolving when the game was copied, and what it still had to do
        // (the cards it exiled go to the bottom of the library) is not in the copy: it says so (#6048).
        var cascade = copy.State.OccurrenceIssues.Should().ContainSingle().Which;
        (cascade.Location, cascade.Reasons, cascade.SourceOrdinal).Should().Be(
            (TriggerOccurrenceLocation.Resolving, StackCopyReason.SuspendedOperation, 2));
        Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
        copy.Game.Services.Stack.GetEntryIds().Should().Equal(ids!);
        var restored = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
        restored.WasFreeCast.Should().BeTrue();
        restored.Card.Should().BeSameAs(copy.State.CardMap[livingEnd.InstanceId]);
        foreach (var card in buried) copy.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        foreach (var card in living) copy.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        var parent = Fingerprint(live.Game);

        // What the copy did carry is still driven, to see what it does with it.
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();

        foreach (var card in buried) copy.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        foreach (var card in living) copy.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        restored.Card.Zone.Should().Be(ZoneType.Graveyard);
        Fingerprint(live.Game).Should().Be(parent);
    }

    [Fact]
    [StackWitness(typeof(DelayedTriggeredAbility))]
    public async Task OtherworldlyJourney_LosesItsWaitingReturn_KnownGap5533()
    {
        using var live = new TestGame();
        var bear = live.Place(live.Bob, "Grizzly Bears");
        var spell = live.Place(live.Alice, "Otherworldly Journey", ZoneType.Hand);
        live.AddMana(live.Alice, "1W");
        (await live.CastAsync(live.Alice, spell, bear)).Should().BeTrue();
        await live.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Exile);
        var waiting = Assert.Single(live.Services.Triggers.WaitingOrDelayed);
        var fork = Fork(live.Game);

        fork.State.OccurrenceIssues.Should().Equal(
            new TriggerOccurrenceIssue(TriggerOccurrenceLocation.DelayedRegistration, 0, waiting.Id,
                null, StackCopyReason.UnsupportedTrigger));
        Assert.Throws<IncompleteStackCopyException>(() => _ = fork.Driver);
        using (fork.UncheckedDriver.Open())
        {
            fork.UncheckedDriver.BeginStep(StepStateType.End);
            await fork.UncheckedDriver.PriorityRoundAsync();
        }
        fork.State.CardMap[bear.InstanceId].Zone.Should().Be(ZoneType.Exile);
        bear.Zone.Should().Be(ZoneType.Exile);

        live.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.End, live.Alice));
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        live.Services.Stack.Top.Should().BeOfType<DelayedTriggeredAbility>();
        await live.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Battlefield); // CR 603.7
        ((Permanent)bear).GetEffectivePower().Should().Be(3);
    }

    [Fact]
    [StackWitness(typeof(StackEntry), typeof(RepeatingDelayedTriggeredAbility))]
    public async Task BeckMakesTwoTargetableOccurrences_KnownGap5533()
    {
        using var live = new TestGame(alice: new(Deck: ["Mountain", "Forest"]), carol: new());
        var beck = live.Place(live.Alice, "Beck // Call", ZoneType.Hand);
        live.AddMana(live.Alice, "GU");
        live.Script(live.Alice).QueueMode(0);
        (await live.CastAsync(live.Alice, beck)).Should().BeTrue();
        await live.ResolveAsync();

        live.Enter(live.Bob, "Grizzly Bears");
        live.Enter(live.Carol, "Grizzly Bears");
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var entries = live.Services.Stack.TargetableEntries().Cast<StackEntry>().ToArray();
        entries.Should().HaveCount(2);
        entries.Should().OnlyContain(entry => entry.Object.GetType() == typeof(RepeatingDelayedTriggeredAbility));
        entries[0].Id.Should().NotBe(entries[1].Id);
        var omitted = live.Services.Stack.GetEntryIds().Select((id, ordinal) =>
            new StackCopyIssue(ordinal, id, StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger)).ToArray();
        foreach (var copy in new[] { Fork(live.Game), SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent()) })
        {
            copy.Game.Services.Stack.Count.Should().Be(0);
            copy.State.StackCopyIssues.Should().Equal(omitted);
            Fork(copy.Game).State.StackCopyIssues.Should().Equal(omitted);
        }

        live.Services.Stack.Remove(entries[1]).Should().BeTrue();
        live.Services.Stack.GetEntryIds().Should().Equal(entries[0].Id);
        await live.ResolveAsync();
        live.Alice.Zones.Hand.GetCards().Should().ContainSingle(); // CR 603.7e, 701.5a
    }

    [Fact]
    [StackWitness(typeof(TriggeredAbility))]
    public async Task MaxSpeedSandwich_KeepsSpellsAndTheFiringInSourceOrder_ThoughTheGrantIsLost()
    {
        using var live = new TestGame();
        var source = live.Place(live.Alice, new Creature("Trigger bearer", "", 1, 2));
        var context = new FrameBuildContext(source, new CardBuildContext(live.Alice, null, live.Services), 0);
        new MaxSpeedDef(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.ModifyPt(new Affected.ThisObject(),
            new QuantityDef.Fixed(2), new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn))).Materialize(context);
        async Task CastShock()
        {
            var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
            live.AddMana(live.Alice, "R");
            (await live.CastAsync(live.Alice, shock, live.Bob)).Should().BeTrue();
        }

        await CastShock();
        SpeedRules.Change(live.Alice, 4);
        live.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.Upkeep, live.Alice));
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        await CastShock();
        SpeedRules.Change(live.Alice, -1);
        source.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
        live.Services.Stack.Count.Should().Be(3);
        var firing = live.Services.Stack.GetAll()[1].Should().BeOfType<TriggeredAbility>().Which;
        firing.SourceObject.Should().Be(source.Ref);

        // CR 113.7a, 603.3: the firing is independent of the grant that made it. A copy carries all three
        // entries in order, with the identity each had, and gives the copy's bearer no grant back.
        var ids = live.Services.Stack.GetEntryIds();
        var before = Fingerprint(live.Game);
        var fork = Fork(live.Game);
        var sibling = Fork(live.Game);
        var child = Fork(fork.Game);
        var siblingBefore = Fingerprint(sibling.Game);
        foreach (var copy in new[] { fork, sibling, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            copy.State.StackCopyIssues.Should().BeEmpty();
            copy.Game.Services.Stack.GetEntryIds().Should().Equal(ids);
            var carried = copy.Game.Services.Stack.GetAll()[1].Should().BeOfType<TriggeredAbility>().Which;
            (carried.Id, carried.Timestamp, carried.SourceObject).Should().Be((firing.Id, firing.Timestamp, source.Ref));
            carried.Should().NotBeSameAs(firing);
            var bearer = (Permanent)copy.Game.Players[0].Zones.Battlefield.GetCards().Single(card => card.InstanceId == source.InstanceId);
            bearer.Abilities.OfType<TriggeredAbility>().Should().BeEmpty("no grant is restored");
            Pump(copy.Game, source).Power.Should().Be(1);
        }

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Pump(fork.Game, source).Power.Should().Be(3);
        fork.Game.Players[1].LifeTotal.Should().Be(16);
        Fingerprint(live.Game).Should().Be(before);
        Fingerprint(sibling.Game).Should().Be(siblingBefore);
        Pump(child.Game, source).Power.Should().Be(1);

        // Without a supplied stack the seated trigger is selected alone, in its place: the spells are reported.
        var implicitCopy = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
        implicitCopy.Game.Services.Stack.GetEntryIds().Should().Equal(ids[1]);
        implicitCopy.State.StackCopyIssues.Select(issue => (issue.SourceOrdinal, issue.EntryId, issue.Kind)).Should().Equal(
            (0, ids[0], StackCopyKind.Spell), (2, ids[2], StackCopyKind.Spell));
        using (implicitCopy.UncheckedDriver.Open()) await implicitCopy.UncheckedDriver.PriorityRoundAsync();
        Pump(implicitCopy.Game, source).Power.Should().Be(3);

        await live.ResolveAsync();
        live.Bob.LifeTotal.Should().Be(16);
        Pump(live.Game, source).Power.Should().Be(3); // CR 113.7a, 603.3
    }

    [Theory]
    [InlineData("Boros Reckoner", "Shock", 18)]
    [InlineData("Screaming Nemesis", "Shock", 18)]
    [InlineData("Boros Reckoner", "Lightning Bolt", 17)]
    [InlineData("Screaming Nemesis", "Lightning Bolt", 17)]
    [StackWitness(typeof(BorosReckonerTrigger), typeof(ScreamingNemesisFactory.ScreamingNemesisTrigger))]
    public async Task DamageTakenTrigger_DealsDamageToItsChosenTarget(string creature, string spell, int life)
    {
        using var live = new TestGame(carol: new());
        var source = live.Place(live.Bob, creature);
        var damage = live.Place(live.Alice, spell, ZoneType.Hand);
        live.SetTurn(live.Alice);
        var agent = live.Script(live.Alice);
        agent.QueuePriorityAt(StepStateType.PreCombatMain, _ => PriorityAction.Pass);
        bool observed = false;
        agent.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var expected = creature == "Boros Reckoner" ? typeof(BorosReckonerTrigger)
                : typeof(ScreamingNemesisFactory.ScreamingNemesisTrigger);
            live.Services.Stack.Top.Should().BeOfType(expected);
            Fork(live.Game).Game.Services.Stack.Count.Should().Be(0, "#5533 drops the damage firing");
            observed = true;
            return PriorityAction.Pass;
        });
        live.AddMana(live.Alice, "R");
        live.Script(live.Bob).QueueTargets([live.Carol]);
        (await live.CastAsync(live.Alice, damage, source)).Should().BeTrue();
        await live.ResolveAsync();
        observed.Should().BeTrue();
        (live.Script(live.Bob).TargetRequestsSeen.Count, live.Carol.LifeTotal)
            .Should().Be((1, life), "CR 603.3d, 608.2h");
    }

    // The three ways a card has the line: a named factory, a definition the generator wrote, and a card read from its text.
    [Theory]
    [InlineData("Mind Stone", "C", 1)]
    [InlineData("Courier's Capsule", "1U", 2)]
    [InlineData("Azorius Locket", "WWUU", 2)]
    public async Task SelfSacrificeDraw_ForksBeforePaymentAndAfterResolutionAreIndependent_AndAStackedOneIsReported(
        string name, string mana, int cards)
    {
        using var live = new TestGame(alice: new TestSeat(Deck: ["Forest", "Island", "Swamp"]), carol: new());
        var stone = (Permanent)live.Place(live.Alice, name);
        live.AddMana(live.Alice, mana);
        live.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (_, _) => true, (intent, _) => intent, oneShot: true, tag: "first draw"));
        var early = Fork(live.Game);
        var ability = stone.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.Count == 3 && a.Costs.OfType<Majik.Core.Costs.ManaCostCost>().Any());
        (await live.ActivateAsync(live.Alice, ability)).Should().BeTrue();
        stone.Zone.Should().Be(ZoneType.Graveyard, "CR 602.2b: paid as it is activated");

        // A fork made while the ability is on the stack reports it as one it cannot copy (CR 602, #5533).
        var expected = live.Services.Stack.GetEntryIds().Select((id, ordinal) =>
            new StackCopyIssue(ordinal, id, StackCopyKind.Activation, StackCopyReason.UnsupportedActivation));
        var seated = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent());
        seated.State.StackCopyIssues.Should().Equal(expected);
        seated.Driver.Should().NotBeNull();
        await ObserveForksAsync(live, copy =>
        {
            copy.State.StackCopyIssues.Should().Equal(expected);
            copy.State.IncompleteStackEntryCount.Should().Be(1);
        });

        await live.ResolveAsync();
        live.Alice.Zones.Hand.GetCards().Should().HaveCount(cards);
        var late = Fork(live.Game);

        // The fork from before the payment still has the stone and no card in hand; the late one has what resolved.
        early.Game.Players[0].ManaPool.Total.Should().Be(mana.Length);
        late.Game.Players[0].ManaPool.Total.Should().Be(0);
        early.Game.Services.Replacements.FindByTag<DrawCardIntent>("first draw").Should().NotBeNull();
        late.Game.Services.Replacements.FindByTag<DrawCardIntent>("first draw").Should().BeNull();
        early.Game.Players[0].Zones.Battlefield.GetCards().Select(c => c.Name).Should().Contain(name);
        early.Game.Players[0].Zones.Hand.GetCards().Should().BeEmpty();
        late.Game.Players[0].Zones.Battlefield.GetCards().Select(c => c.Name).Should().NotContain(name);
        late.Game.Players[0].Zones.Graveyard.GetCards().Select(c => c.Name).Should().Contain(name);
        late.Game.Players[0].Zones.Hand.GetCards().Should().HaveCount(cards);
        live.Alice.Zones.Hand.GetCards().Should().HaveCount(cards);
        live.Alice.ManaPool.Total.Should().Be(0);
    }

    private static async Task ActivateWolfRun(TestGame live, Permanent target, int x)
    {
        var land = (Permanent)live.Place(live.Alice, "Kessig Wolf Run");
        live.AddMana(live.Alice, $"{x}RG");
        live.Script(live.Alice).QueueX(x);
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        (await live.ActivateAsync(live.Alice, ability, target)).Should().BeTrue();
        land.IsTapped.Should().BeTrue();
    }

    private static (int Power, bool Trample) Pump(Majik.Core.Game.Game game, Permanent original)
    {
        var bear = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Single(card => card.InstanceId == original.InstanceId);
        using var scope = game.EnterScope();
        return (bear.GetEffectivePower(), CombatAbilities.HasKeyword(bear, "Trample"));
    }

    private static int Spirits(Player player) => player.Zones.Battlefield.GetCards().Count(card => card.Name == "Spirit");

    internal static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(1),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
        EmbeddedCardRepository.Shared);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount,
            includeStackIdentity: true);

    private static async Task ObserveForksAsync(TestGame live, Action<SandboxGame> observe)
    {
        var before = Fingerprint(live.Game);
        var fork = Fork(live.Game);
        var sibling = Fork(live.Game);
        var child = Fork(fork.Game);
        var siblingBefore = Fingerprint(sibling.Game);
        foreach (var copy in new[] { child, fork })
        {
            observe(copy);
            if (!copy.State.IsComplete)
                Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
            else
                using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            observe(copy);
            Fingerprint(live.Game).Should().Be(before);
            Fingerprint(sibling.Game).Should().Be(siblingBefore);
        }
    }
}
