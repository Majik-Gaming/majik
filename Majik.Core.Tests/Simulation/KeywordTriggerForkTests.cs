using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class KeywordTriggerForkTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PersistAndUndyingReturnToTheirOwnersWithCountersAtEntry(bool stacked, bool supplied)
    {
        using var live = new TestGame(carol: new());
        var finks = (Permanent)live.Place(live.Alice, "Kitchen Finks");
        var wolf = (Permanent)live.Place(live.Carol, "Young Wolf");
        using (live.Game.EnterScope()) live.Services.Effects.Register(ControlEffects.Gain(finks, live.Bob));
        live.Leave(finks, ZoneType.Graveyard);
        live.Leave(wolf, ZoneType.Graveyard);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var ids = live.Services.Stack.GetEntryIds();
        var before = StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount);

        using var fork = new GameCopy(live, withStack: supplied);
        fork.Sandbox.State.IsComplete.Should().BeTrue();
        fork.Services.Stack.GetEntryIds().Should().Equal(ids);
        fork.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 2);
        using (var child = fork.Fork()) await CheckReturn(child);
        using (var sibling = new GameCopy(live, withStack: supplied))
        {
            // CR 400.7: even another occurrence in the same graveyard is a new object.
            await sibling.MoveAsync(sibling.Of(wolf), ZoneType.Exile);
            await sibling.MoveAsync(sibling.Of(wolf), ZoneType.Graveyard);
            await sibling.ResolveAsync();
            sibling.Of(wolf).Zone.Should().Be(ZoneType.Graveyard);
            sibling.Of(finks).Zone.Should().Be(ZoneType.Battlefield);
        }

        await CheckReturn(fork);
        StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount).Should().Be(before);
        await live.ResolveAsync();
        (finks.Zone, wolf.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield));

        async Task CheckReturn(GameCopy copy)
        {
            var localFinks = copy.Of(finks);
            var localWolf = copy.Of(wolf);
            var observed = new Dictionary<Permanent, int>();
            copy.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(moved =>
            {
                if (moved.ToZone != ZoneType.Battlefield) return;
                if (ReferenceEquals(moved.Card, localFinks))
                    observed.Add(localFinks, localFinks.Counters.Count(CounterType.MinusOneMinusOne));
                if (ReferenceEquals(moved.Card, localWolf))
                    observed.Add(localWolf, localWolf.Counters.Count(CounterType.PlusOnePlusOne));
            });

            await copy.ResolveAsync();

            // CR 702.79a, 702.93a, 122.6: the counters are part of entering.
            observed.Should().Contain(localFinks, 1).And.Contain(localWolf, 1);
            var seats = copy.Game.Players;
            localFinks.Controller.Should().BeSameAs(seats[0]);
            localWolf.Controller.Should().BeSameAs(seats[2]);
            (seats[0].LifeTotal, seats[1].LifeTotal).Should().Be((22, 20));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyCarriesOnlyTheDeathThatSurvivedCompetingReplacements(bool supplied)
    {
        using var live = new TestGame(carol: new());
        var finks = (Permanent)live.Place(live.Alice, "Kitchen Finks");
        var wolf = (Permanent)live.Place(live.Carol, "Young Wolf");
        var exileOnce = new LambdaReplacement<ZoneMoveIntent>(ProposedDeath,
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true, tag: "Exile once");
        live.Services.Replacements.Register(exileOnce);
        live.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, history) => ProposedDeath(intent, history) && ReferenceEquals(intent.Card, finks),
            (intent, _) => intent with { ToZone = ZoneType.Hand }, tag: "Return to hand"));

        var sweep = new TriggeredAbility(live.Alice, live.Alice, Triggers.OnDies(finks),
            effects: [new Effect("Move both creatures to their graveyards", context =>
                live.Services.Zones.MoveCardsToAsync(
                    [new ZoneMove(finks, ZoneType.Graveyard), new ZoneMove(wolf, ZoneType.Graveyard)], context))]);
        live.Services.Stack.Push(sweep);
        var sweepEntry = live.Services.Stack.TopEntryId;
        SandboxGame? interrupted = null;
        live.SetAgent(live.Alice, new ReplacementOrderAgent(orders =>
        {
            orders.Should().HaveCount(2);
            finks.Zone.Should().Be(ZoneType.Battlefield);
            wolf.Zone.Should().Be(ZoneType.Battlefield);
            interrupted = SandboxGame.From(live.Players, new GameRandom(9), _ => new ScriptedAgent(),
                supplied ? live.Services.Stack : null);
            var choice = Array.FindIndex(orders.ToArray(), order => order.StartsWith("Exile once", StringComparison.Ordinal));
            choice.Should().BeGreaterThanOrEqualTo(0);
            return choice;
        }));
        using (live.Game.EnterScope())
            await live.Services.Resolver.ResolveTopAsync(live.Services.Stack, game: live.Context());

        var suspended = Assert.IsType<SandboxGame>(interrupted);
        var issue = suspended.State.OccurrenceIssues.Should().ContainSingle().Which;
        (issue.Location, issue.EntryId, issue.Reasons).Should().Be(
            (TriggerOccurrenceLocation.Resolving, sweepEntry, StackCopyReason.SuspendedOperation));
        suspended.Game.Services.Triggers.PendingCount.Should().Be(0);
        (finks.Zone, wolf.Zone).Should().Be((ZoneType.Exile, ZoneType.Graveyard)); // CR 614.6, 616.1, 700.4
        live.Services.Replacements.Registered<ZoneMoveIntent>().Should().NotContain(exileOnce);
        live.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.Source.Should().BeSameAs(wolf);

        using var copy = new GameCopy(live, withStack: supplied);
        copy.Sandbox.State.IsComplete.Should().BeTrue();
        copy.Services.Triggers.PendingCount.Should().Be(1);
        using var child = copy.Fork();
        foreach (var branch in new[] { copy, child })
        {
            await branch.ResolveAsync();
            branch.Of(finks).Zone.Should().Be(ZoneType.Exile);
            branch.Of(wolf).Zone.Should().Be(ZoneType.Battlefield);
            branch.Of(wolf).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        }
        (finks.Zone, wolf.Zone).Should().Be((ZoneType.Exile, ZoneType.Graveyard));
        live.Services.Triggers.PendingCount.Should().Be(1);

        static bool ProposedDeath(ZoneMoveIntent intent, IReadOnlyList<object> _) =>
            intent.FromZone == ZoneType.Battlefield && intent.ToZone == ZoneType.Graveyard;
    }

    private sealed class ReplacementOrderAgent(Func<IReadOnlyList<string>, int> choose) : StubAgent, IPlayerAgent
    {
        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders,
            CancellationToken ct = default) => Task.FromResult(choose(orders));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DoubledLivingWeaponCreatesOnceAndReportsTheOpenBearerChoice(bool stacked, bool supplied)
    {
        using var live = new TestGame(carol: new());
        live.Services.Replacements.Register(TokenDoublerReplacement.ForController(live.Alice));
        var skull = (Permanent)await live.EnterAsync(live.Alice, "Batterskull");
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        using var copy = new GameCopy(live, withStack: supplied);
        var entered = new List<Creature>();
        copy.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Creature { IsToken: true } germ) entered.Add(germ);
        });
        SandboxGame? interrupted = null;
        copy.Script(live.Alice).QueueFromBattlefield(candidates =>
        {
            interrupted = SandboxGame.From(copy.Game.Players, new GameRandom(9), _ => new ScriptedAgent(),
                copy.Services.Stack);
            return candidates[1];
        });
        await copy.ResolveAsync();

        entered.Should().HaveCount(2);
        copy.Of(live.Alice).Zones.Battlefield.GetCards().Should().NotContain(entered[0]);
        copy.Of(skull).AttachedTo.Should().BeSameAs(entered[1]);
        interrupted.Should().NotBeNull();
        interrupted!.State.OccurrenceIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.SuspendedOperation);
        Assert.Throws<IncompleteStackCopyException>(() => interrupted.Driver);
        skull.AttachedTo.Should().BeNull();
        live.Alice.Zones.Battlefield.GetCards().Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StormCopiesItsAnnouncedSpellAndUsesLastKnownInputOnlyAfterDeparture(bool stacked, bool departed)
    {
        using var live = new TestGame(carol: new());
        live.SetTurn(live.Alice);
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        var grapeshot = live.Place(live.Alice, "Grapeshot", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, live.Bob)).Should().BeTrue();
        await live.ResolveAsync();
        live.AddMana(live.Alice, "1R");
        (await live.CastAsync(live.Alice, grapeshot, live.Carol)).Should().BeTrue();
        var spell = (Majik.Core.Spells.Spell)live.Services.Stack.Top!;
        if (departed)
        {
            Majik.Core.Services.SpellCopier.RetainCast(spell);
            using var scope = live.Game.EnterScope();
            Majik.Core.CardData.OracleSpellBinder.CounterSpell(live.Services.Stack, spell).Should().BeTrue();
        }
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        var partial = SandboxGame.From(live.Players, new Majik.Core.Random.GameRandom(1),
            _ => new Majik.Core.Players.Agents.ScriptedAgent { PlainAnswers = true });
        partial.State.IsComplete.Should().Be(departed);
        if (!departed)
        {
            if (stacked)
                partial.State.StackCopyIssues.Should().Contain(i => i.Kind == StackCopyKind.Trigger
                    && i.Reasons == StackCopyReason.UnmappedOperand);
            else
                partial.State.OccurrenceIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.UnmappedOperand);
        }

        var empty = GameBuilder.BuildDetached().Services.Stack;
        var emptySelection = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent(), empty);
        emptySelection.Game.Services.Stack.Count.Should().Be(0);
        emptySelection.State.IsComplete.Should().Be(stacked || departed);
        emptySelection.Game.Services.Triggers.PendingCount.Should().Be(!stacked && departed ? 1 : 0);
        if (!stacked && !departed)
            emptySelection.State.OccurrenceIssues.Should().ContainSingle().Which.Reasons.Should().Be(StackCopyReason.UnmappedOperand);

        using (var copy = new GameCopy(live))
        {
            using (var child = copy.Fork()) await Check(child, copy.Of(live.Alice), departed ? 19 : 18);
            await Check(copy, live.Alice, departed ? 19 : 18);
        }
        if (departed)
        {
            using var implicitCopy = new GameCopy(live, withStack: false);
            await Check(implicitCopy, live.Alice, 19);
        }
        live.Carol.LifeTotal.Should().Be(20);
        live.Script(live.Alice).QueueTargets([]);
        await live.ResolveAsync();
        live.Carol.LifeTotal.Should().Be(departed ? 19 : 18);

        async Task Check(GameCopy copy, Majik.Core.Players.Player caster, int expectedLife)
        {
            var firing = stacked
                ? (TriggeredAbility)copy.Services.Stack.Top!
                : (TriggeredAbility)copy.Services.Triggers.WaitingOrDelayed.Single();
            var input = firing.Firing.CastSpell!;
            input.Should().NotBeSameAs(spell);
            input.Card.Should().BeSameAs(copy.Of(grapeshot));
            var retained = ((Majik.Core.Spells.Spell)input).RetainedCopyValues;
            if (departed)
            {
                var expected = spell.RetainedCopyValues!;
                retained.Should().NotBeNull();
                retained!.Face!.Name.Should().Be(expected.Face!.Name);
                retained.ManaValueBasis.Should().Be(expected.ManaValueBasis);
                GameGraph.Of(retained).SharedWith(GameGraph.Of(expected)).Should().BeEmpty();
            }
            else retained.Should().BeNull();
            copy.Services.Stack.GetAll().Contains(input).Should().Be(!departed);
            copy.Script(caster).QueueTargets([]);
            await copy.ResolveAsync();
            copy.Game.Players[2].LifeTotal.Should().Be(expectedLife); // CR 608.2h, 702.40a, 707.10
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWardEntrySelectsOneOfTwoFiringsOfTheSameObject(bool ambiguous)
    {
        using var live = new TestGame(carol: new());
        var wings = (Permanent)live.Place(live.Alice, "Wings of the Guard");
        var terror = (Permanent)live.Place(live.Carol, "Tolarian Terror");
        var shared = Melee.Build(wings, live.Alice);
        var ward = terror.Abilities.OfType<TriggeredAbility>().Single(t => t.KeywordName == "Ward");
        live.Services.Stack.Push(shared);
        var first = live.Services.Stack.TopEntryId!.Value;
        live.Services.Stack.Push(shared);
        var second = live.Services.Stack.TopEntryId!.Value;
        first.Should().NotBe(second);
        ward.RestoreFiring(ward.Firing with { TargetingEntry = ambiguous ? shared : new StackEntry(shared, second) });
        live.Services.Triggers.EnqueuePending(ward);

        var fork = SandboxGame.From(live.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack);
        if (ambiguous)
        {
            fork.State.OccurrenceIssues.Should().Equal(new TriggerOccurrenceIssue(
                TriggerOccurrenceLocation.Waiting, 0, ward.Id, null, StackCopyReason.UnmappedOperand));
            Assert.Throws<IncompleteStackCopyException>(() => fork.Driver);
        }
        else
        {
            var entries = fork.Game.Services.Stack.GetAll();
            entries[0].Should().NotBeSameAs(entries[1]);
            var copiedWard = (TriggeredAbility)fork.Game.Services.Triggers.WaitingOrDelayed.Single();
            var target = copiedWard.Firing.TargetingEntry.Should().BeOfType<StackEntry>().Subject;
            target.EntryId.Should().Be(second);
            target.Object.Should().BeSameAs(entries[1]);
            var resolved = new List<IStackObject>();
            fork.Game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e => resolved.Add(e.StackObject));
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            resolved.Should().Equal(copiedWard, entries[0]);
        }
        live.Services.Stack.GetEntryIds().Should().Equal(first, second);
        live.Services.Triggers.PendingCount.Should().Be(1);
    }

    [Theory]
    [InlineData("counter")]
    [InlineData("exile")]
    [InlineData("suppressed")]
    [InlineData("face down")]
    public async Task DeathsThatDoNotFireAreAbsentFromBothForks(string obstacle)
    {
        using var live = new TestGame(carol: new());
        var finks = (Permanent)live.Place(live.Alice, "Kitchen Finks");
        var wolf = (Permanent)live.Place(live.Bob, "Young Wolf");
        switch (obstacle)
        {
            case "counter":
                Majik.Core.Services.CountersService.Add(finks, CounterType.MinusOneMinusOne, 1);
                Majik.Core.Services.CountersService.Add(wolf, CounterType.PlusOnePlusOne, 1);
                break;
            case "exile":
                live.Enter(live.Carol, "Rest in Peace");
                await live.ResolveAsync();
                break;
            case "suppressed":
                using (live.Game.EnterScope())
                {
                    live.Services.Effects.Register(AbilityEffects.LoseAll(finks));
                    live.Services.Effects.Register(AbilityEffects.LoseAll(wolf));
                }
                break;
            case "face down":
                finks.MarkFaceDown();
                wolf.MarkFaceDown();
                break;
        }
        live.Leave(finks, ZoneType.Graveyard);
        live.Leave(wolf, ZoneType.Graveyard);

        foreach (var supplied in new[] { false, true })
        {
            using var copy = new GameCopy(live, withStack: supplied);
            copy.Sandbox.State.IsComplete.Should().BeTrue();
            copy.Services.Triggers.PendingCount.Should().Be(0);
            await copy.ResolveAsync();
            copy.Of(finks).Zone.Should().Be(obstacle == "exile" ? ZoneType.Exile : ZoneType.Graveyard);
            copy.Of(wolf).Zone.Should().Be(obstacle == "exile" ? ZoneType.Exile : ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(false, "Tolarian Terror")]
    [InlineData(true, "Tolarian Terror")]
    [InlineData(true, "Sedgemoor Witch")]
    [InlineData(true, "Maha, Its Feathers Night")]
    [InlineData(true, "Valgavoth, Terror Eater")]
    public async Task WardKeepsTheExactLowerSpellEntry(bool stacked, string wardBearer)
    {
        using var live = new TestGame(carol: new());
        var terror = live.Place(live.Carol, wardBearer);
        var counteredTo = wardBearer == "Valgavoth, Terror Eater" ? ZoneType.Exile : ZoneType.Graveyard;
        live.Alice.LoseLife(18); // Cannot pay the life ward either.
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, terror)).Should().BeTrue();
        var entryId = live.Services.Stack.TopEntryId!.Value;
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        using (var fork = new GameCopy(live))
        {
            await ResolveWard(fork);
        }

        var partial = SandboxGame.From(live.Players, new Majik.Core.Random.GameRandom(7),
            _ => new Majik.Core.Players.Agents.ScriptedAgent());
        partial.State.IsComplete.Should().BeFalse();
        if (stacked)
            partial.State.StackCopyIssues.Should().Contain(x => x.Kind == StackCopyKind.Trigger
                && x.Reasons == StackCopyReason.UnmappedOperand);
        else
            partial.State.OccurrenceIssues.Should().ContainSingle()
                .Which.Reasons.Should().Be(StackCopyReason.UnmappedOperand);

        shock.Zone.Should().Be(ZoneType.Stack);
        await live.ResolveAsync();
        shock.Zone.Should().Be(counteredTo);

        async Task ResolveWard(GameCopy copy)
        {
            using (var child = copy.Fork()) await Check(child);
            await Check(copy);
        }

        async Task Check(GameCopy copy)
        {
            var firing = stacked
                ? (TriggeredAbility)copy.Services.Stack.Top!
                : (TriggeredAbility)copy.Services.Triggers.WaitingOrDelayed.Single();
            var target = firing.Firing.TargetingEntry;
            StackEntry.Unwrap(target!).Should().BeSameAs(copy.Services.Stack.GetAll()[0]);
            copy.Services.Stack.GetEntryIds()[0].Should().Be(entryId);
            var resolutions = new List<IStackObject>();
            copy.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e => resolutions.Add(e.StackObject));
            await copy.ResolveAsync();
            resolutions.Should().Equal(firing); // CR 702.21a: ward counters the lower spell.
            copy.Of(shock).Zone.Should().Be(counteredTo);
        }
    }
}
