using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.ValueObjects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public class DividedSpellForkTests
{
    [Fact]
    public void AShareNamesTheObjectInItsOwnSlotAfterAReturn()
    {
        using var game = new TestGame();
        var bear = (Card)game.Place(game.Bob, "Grizzly Bears");
        var spell = new Spell(game.Place(game.Alice, "Arc Lightning", ZoneType.Hand), game.Alice);
        spell.AnnouncedTargets = [[bear], [game.Bob]];
        var before = bear.Ref;
        game.Leave(bear, ZoneType.Exile);
        game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield);
        // CR 115.3, 115.7, 400.7. A second instance of "target" now names the returned bear.
        spell.ChosenTargets[1] = bear;
        spell.DamageDivisionSlot = 1;
        spell.ChosenDamageDivision = [new DamageAllocation(bear, 0, 3)];
        var stamps = new List<ObjectRef?>();
        var copy = new Spell(spell.Card, game.Alice);
        spell.CopyTargetsInto(copy, (chosen, stamp) =>
        {
            stamps.Add(stamp);
            return chosen;
        });
        Assert.NotEqual(before, bear.Ref);
        Assert.Equal(new ObjectRef?[] { before, bear.Ref, bear.Ref }, stamps);
        Assert.Null(copy.HeldTargetsForChange().Slots[0][0].Current);
        Assert.Same(bear, copy.HeldTargetsForChange().Slots[1][0].Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [StackWitness(typeof(Spell))]
    public async Task ArcLightning_ResolvesAnnouncedSharesInTheFork(bool retainedCopy)
    {
        using var live = new TestGame(carol: new());
        var card = live.Place(live.Alice, "Arc Lightning", ZoneType.Hand);
        live.AddMana(live.Alice, "2R");
        live.Script(live.Alice).QueueTargets([live.Bob, live.Carol]);
        live.Script(live.Alice).QueueDamageDivision(1, 2);
        (await live.CastAsync(live.Alice, card)).Should().BeTrue();

        if (retainedCopy) CopyAfterDeparture(live, Assert.IsType<Spell>(live.Services.Stack.Top));

        var before = StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount,
            includeStackIdentity: true);
        var fork = Fork();
        var bob = fork.State.PlayerMap[live.Bob];
        var carol = fork.State.PlayerMap[live.Carol];
        var spell = Assert.IsType<Spell>(fork.State.Stack!.Top);
        live.Services.Stack.TopEntryId.Should().Be(spell.Id);
        spell.DamageDivisionSlot.Should().Be(0);
        spell.HeldTargetsForChange().Slots.Should().ContainSingle().Which.Select(t => t.Chosen).Should().Equal(bob, carol);
        spell.ChosenDamageDivision!.Select(share => (share.Target, share.TargetSlotPosition, share.Amount))
            .Should().Equal((bob, 0, 1), (carol, 1, 2));

        // CR 405, 601.2d: the driver sees the announced occurrence and its shares.
        Assert.Same(fork.State.Stack, fork.Game.Services.Stack);
        Assert.Same(spell, fork.Game.Services.Stack.Top);
        var entryId = live.Services.Stack.TopEntryId!.Value;
        fork.Game.Services.Stack.TopEntryId.Should().Be(entryId);
        fork.State.StackCopyIssues.Should().BeEmpty();
        (bob.LifeTotal, carol.LifeTotal).Should().Be((20, 20));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        (bob.LifeTotal, carol.LifeTotal).Should().Be((19, 18));
        fork.Game.Services.Stack.Count.Should().Be(0);
        StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount,
            includeStackIdentity: true)
            .Should().Be(before);

        await live.ResolveAsync();
        (live.Bob.LifeTotal, live.Carol.LifeTotal).Should().Be((19, 18));

        SandboxGame Fork() => SandboxGame.From(live.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, live.Services.Stack,
            live.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ModalSpell_KeepsBothChoicesAndTheBounceSlot(bool retainedCopy)
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Carol, "Grizzly Bears");
        var draw = live.Place(live.Alice, "Island", ZoneType.Library);
        var command = live.Place(live.Alice, "Cryptic Command", ZoneType.Hand);
        live.AddMana(live.Alice, "1UUU");
        live.Script(live.Alice).QueueModes([3, 1]);
        (await live.CastAsync(live.Alice, command, bear)).Should().BeTrue();

        if (retainedCopy) CopyAfterDeparture(live, Assert.IsType<Spell>(live.Services.Stack.Top));

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var spell = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
        Assert.Same(Assert.IsType<Spell>(live.Services.Stack.Top).Program, spell.Program);
        spell.Program!.Modes.Should().Equal(3, 1);
        spell.HeldTargetsForChange().Slots[1].Should().ContainSingle()
            .Which.Chosen.Should().BeSameAs(copy.State.CardMap[bear.InstanceId]);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.CardMap[bear.InstanceId].Zone.Should().Be(ZoneType.Hand);
        copy.State.CardMap[draw.InstanceId].Zone.Should().Be(ZoneType.Hand);
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ModalSpell_ExecutesInPrintedOrder()
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Carol, "Grizzly Bears");
        var draw = live.Place(live.Alice, "Island", ZoneType.Library);
        var command = live.Place(live.Alice, "Cryptic Command", ZoneType.Hand);
        live.AddMana(live.Alice, "1UUU");
        live.Script(live.Alice).QueueModes([3, 1]);
        (await live.CastAsync(live.Alice, command, bear)).Should().BeTrue();

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var forkBear = copy.State.CardMap[bear.InstanceId];
        var forkDraw = copy.State.CardMap[draw.InstanceId];
        var liveZonesAtDraw = new List<ZoneType>();
        var forkZonesAtDraw = new List<ZoneType>();
        live.Services.EventBus.Subscribe<CardDrawnEvent>(drawn =>
        {
            if (ReferenceEquals(drawn.Card, draw)) liveZonesAtDraw.Add(bear.Zone);
        });
        copy.Game.Services.EventBus.Subscribe<CardDrawnEvent>(drawn =>
        {
            if (ReferenceEquals(drawn.Card, forkDraw)) forkZonesAtDraw.Add(forkBear.Zone);
        });

        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
        liveZonesAtDraw.Should().BeEmpty();
        bear.Zone.Should().Be(ZoneType.Battlefield);
        draw.Zone.Should().Be(ZoneType.Library);
        await live.ResolveAsync();

        liveZonesAtDraw.Should().Equal([ZoneType.Hand], "the bounce is printed before the draw (CR 608.2c)");
        forkZonesAtDraw.Should().Equal([ZoneType.Hand], "the fork follows the same printed order");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KickerAndX_ResolveWithTheirOwnPaidValues(bool retainedCopy)
    {
        using var live = new TestGame(carol: new());
        var blaze = live.Place(live.Alice, "Blaze", ZoneType.Hand);
        var vines = live.Place(live.Bob, "Vines of Vastwood", ZoneType.Hand);
        var bear = live.Place(live.Bob, "Grizzly Bears");
        live.AddMana(live.Alice, "3R");
        live.Script(live.Alice).QueueX(3);
        (await live.CastAsync(live.Alice, blaze, live.Carol)).Should().BeTrue();
        live.AddMana(live.Bob, "GG");
        live.Script(live.Bob).QueueTargets([bear]);
        (await live.ActAsync(live.Bob, new PriorityAction.CastSpell(vines, [],
            AdditionalCosts: [new KickerAdditionalCost(vines, ManaCost.Parse("G"))]))).Should().BeTrue(
            string.Join("; ", live.Script(live.Bob).ActionsReversed));

        if (retainedCopy)
        {
            var casts = live.Services.Stack.GetAll().Cast<Spell>().ToArray();
            foreach (var cast in casts) CopyAfterDeparture(live, cast);
        }

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var spells = copy.Game.Services.Stack.GetAll().Cast<Spell>().ToArray();
        spells[0].ChosenX.Should().Be(3);
        spells[1].WasKicked.Should().BeTrue();
        spells[1].TimesKicked.Should().Be(1);
        var kicked = Assert.IsType<Spell>(live.Services.Stack.Top);
        Assert.NotNull(kicked.Program);
        Assert.Same(kicked.Program, spells[1].Program);
        Assert.NotSame(kicked.RetargetRequests, spells[1].RetargetRequests);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.PlayerFor(live.Carol).LifeTotal.Should().Be(17);
        using (copy.Game.EnterScope())
            ((Permanent)copy.State.CardMap[bear.InstanceId]).GetEffectivePower().Should().Be(6);
        copy.State.PlayerFor(live.Alice).ManaPool.Total.Should().Be(0);
        copy.State.PlayerFor(live.Bob).ManaPool.Total.Should().Be(0);
        live.Carol.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GiftRecipient_IsMappedAndTheGiftIsDeliveredOnce(bool retainedCopy)
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Bob, "Grizzly Bears");
        var maw = live.Place(live.Alice, "Into the Flood Maw", ZoneType.Hand);
        live.Script(live.Alice).QueueGiftRecipient(live.Carol);
        live.AddMana(live.Alice, "U");
        (await live.CastAsync(live.Alice, maw, bear)).Should().BeTrue(
            string.Join("; ", live.Script(live.Alice).ActionsReversed));
        var original = Assert.IsType<Spell>(live.Services.Stack.Top);
        original.GiftRecipient.Should().BeSameAs(live.Carol);
        if (retainedCopy) CopyAfterDeparture(live, original);

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var restored = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
        var recipient = copy.State.PlayerFor(live.Carol);
        restored.GiftRecipient.Should().BeSameAs(recipient);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.CardMap[bear.InstanceId].Zone.Should().Be(ZoneType.Hand);
        recipient.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Fish Token");
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static void CopyAfterDeparture(TestGame game, Spell spell)
    {
        using var scope = game.Game.EnterScope();
        SpellCopier.RetainCast(spell);
        OracleSpellBinder.CounterSpell(game.Services.Stack, spell).Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        copy.RetainedCopyValues.Should().NotBeNull();
        copy.IsCopy.Should().BeTrue();
        copy.Card.Should().NotBeSameAs(spell.Card);
    }

    [Fact]
    public async Task Flashback_ExilesTheRestoredSpellAfterItResolves()
    {
        using var live = new TestGame(alice: new(Deck: ["Island"]));
        var think = live.Place(live.Alice, "Think Twice", ZoneType.Graveyard);
        live.AddMana(live.Alice, "2U");
        (await live.ActAsync(live.Alice, new PriorityAction.CastSpell(think, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse("2U"))))).Should().BeTrue();

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.PlayerFor(live.Alice).Zones.Hand.Count.Should().Be(1);
        copy.State.CardMap[think.InstanceId].Zone.Should().Be(ZoneType.Exile);
        think.Zone.Should().Be(ZoneType.Stack);
    }

    [Fact]
    public async Task RestoreIsSilentAndKeepsRepeatedEntryAndObjectIds()
    {
        using var live = new TestGame();
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, live.Bob)).Should().BeTrue();
        var original = Assert.IsType<Spell>(live.Services.Stack.Top);
        live.Services.Stack.Push(original);
        var (game, state) = GameBuilder.BuildCopy(live.Players, cards: live.Services.Cards);
        var nextId = ((DeterministicIdSource)game.IdSource!).ForACopy().NextId();
        var added = new List<StackObjectAddedEvent>();
        var targeted = new List<TargetsChosenEvent>();
        var cast = new List<SpellCastEvent>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added.Add);
        game.Services.EventBus.Subscribe<TargetsChosenEvent>(targeted.Add);
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast.Add);
        using (game.EnterScope())
            game.Services.Stack.RestoreFrom(live.Services.Stack, state.CardMap, state.PlayerMap, state.Rebinder,
                game.Services);

        var restored = Assert.IsType<Spell>(game.Services.Stack.Top);
        restored.Id.Should().Be(original.Id);
        restored.Timestamp.Should().Be(original.Timestamp);
        game.Services.Stack.GetAll().Should().Equal(restored, restored);
        game.Services.Stack.GetEntryIds().Should().Equal(live.Services.Stack.GetEntryIds());
        game.IdSource!.NextId().Should().Be(nextId);
        added.Should().BeEmpty();
        targeted.Should().BeEmpty();
        cast.Should().BeEmpty();
    }

    [Fact]
    public async Task ASpellTargetOutsideTheGame_IsReportedWithoutRetainingThePlayer()
    {
        using var live = new TestGame(carol: new());
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        Assert.True(await live.CastAsync(live.Alice, shock, live.Carol));
        // Even with every seat present, a supplied stack can name a player of another game.
        var other = GameBuilder.BuildDetached("Visitor");
        Assert.IsType<Spell>(live.Services.Stack.Top).ChosenTargets[0] = other.Players[0];

        var (copy, state) = GameBuilder.BuildCopy(live.Players, live.Services.Stack, cards: live.Services.Cards);

        state.StackCopyIssues.Should().Equal(new StackCopyIssue(0, live.Services.Stack.TopEntryId!.Value,
            StackCopyKind.Spell, StackCopyReason.MissingSpellProgram | StackCopyReason.UnmappedOperand));
        state.IncompleteStackEntryCount.Should().Be(1);
        GameGraph.Of(copy).SharedWith(GameGraph.Of(live.Game, other)).Should().BeEmpty();
    }

    [Fact]
    public async Task Template_RedirectUsesOnlyTheForkAndMissingPrintingRefusesPlay()
    {
        using var live = new TestGame(carol: new());
        var shock = live.Place(live.Alice, "Precision Bolt", ZoneType.Hand);
        live.AddMana(live.Alice, "RRR");
        Assert.True(await live.CastAsync(live.Alice, shock, live.Bob));
        var original = Assert.IsType<Spell>(live.Services.Stack.Top);
        Assert.True(original.Program!.Origin.SharedTemplate);

        var missing = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent(),
            live.Services.Stack, live.Services.TurnState, new EmbeddedCardRepository(() => []));
        Assert.Equal(StackCopyReason.MissingSpellProgram, Assert.Single(missing.State.StackCopyIssues).Reasons);
        Assert.Throws<IncompleteStackCopyException>(() => missing.Driver);

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var spell = Assert.IsType<Spell>(fork.Game.Services.Stack.Top);
        using (fork.Driver.Open())
        {
            // CR 115.7: a redirect can be the first use of the destination's target requirements.
            Assert.True(spell.TryRedirectTarget(0, fork.State.PlayerFor(live.Carol)));
            Assert.NotSame(original.RetargetRequests, spell.RetargetRequests);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(17, fork.State.PlayerFor(live.Carol).LifeTotal);
        Assert.Equal(20, fork.State.PlayerFor(live.Bob).LifeTotal);
        Assert.Same(live.Bob, Assert.Single(original.ChosenTargets));
    }

    [Fact]
    public async Task BlinkedTarget_RemainsIllegalInChildAndSibling()
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Carol, "Grizzly Bears");
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        Assert.True(await live.CastAsync(live.Alice, shock, bear));
        live.Leave(bear, ZoneType.Exile);
        live.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, live.Carol);

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var copy in new[] { child, fork, StackForkKnownGapsTests.Fork(live.Game) })
        {
            // CR 400.7, 608.2b: a fork must not take a fresh stamp for the returned creature.
            var spell = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
            Assert.False(spell.IsTargetLegal(0));
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Battlefield, copy.State.CardMap[bear.InstanceId].Zone);
            Assert.Equal(ZoneType.Graveyard, copy.State.CardMap[shock.InstanceId].Zone);
        }
        Assert.Equal(ZoneType.Stack, shock.Zone);
    }

    [Fact]
    public async Task RulesCopyAfterOriginalLeaves_Resolves()
    {
        using var live = new TestGame(carol: new());
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        Assert.True(await live.CastAsync(live.Alice, shock, live.Carol));
        var stack = live.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(stack, original, live.Bob);
        var duplicate = Assert.IsType<Spell>(stack.Top);
        Assert.True(stack.Remove(original));
        live.Services.Zones.MoveCard(shock, ZoneType.Stack, ZoneType.Graveyard, live.Alice);

        // CR 707.10: only the copy survives and uses its own controller.
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var restored = Assert.IsType<Spell>(fork.Game.Services.Stack.Top);
        Assert.True(restored.IsCopy);
        Assert.Equal(duplicate.Id, restored.Id);
        Assert.Same(fork.State.PlayerFor(live.Bob), restored.Controller);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(18, fork.State.PlayerFor(live.Carol).LifeTotal);
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[shock.InstanceId].Zone);
        Assert.Equal(20, live.Carol.LifeTotal);
        await live.ResolveAsync();
        Assert.Equal(18, live.Carol.LifeTotal);
    }

    [Fact]
    public async Task Counterspell_CountersTheLowerShockOnceInEachDriverStack()
    {
        using var live = new TestGame(carol: new());
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        var response = live.Place(live.Bob, "Counterspell", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        live.AddMana(live.Bob, "UU");
        (await live.CastAsync(live.Alice, shock, live.Carol)).Should().BeTrue();
        (await live.CastAsync(live.Bob, response, live.Services.Stack.Top!)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState);
        var child = SandboxGame.From(fork.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.Game.Services.TurnState);
        foreach (var copy in new[] { child, fork })
        {
            var view = copy.State.Stack!;
            view.GetEntryIds().Should().Equal(live.Services.Stack.GetEntryIds());
            var spells = view.GetAll().Cast<Spell>().ToArray();
            spells[1].ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(spells[0]);
            Assert.Same(view, copy.Game.Services.Stack);
            view.Count.Should().Be(2);
            copy.State.StackCopyIssues.Should().BeEmpty();
            var source = copy == child ? fork.Game : live.Game;
            var sourceSpells = source.Services.Stack.GetAll().Cast<Spell>().ToArray();
            for (int i = 0; i < spells.Length; i++)
            {
                Assert.NotNull(sourceSpells[i].Program);
                Assert.Same(sourceSpells[i].Program, spells[i].Program);
                Assert.NotSame(sourceSpells[i].Card, spells[i].Card);
            }
            GameGraph.Of(copy.Game).SharedWith(GameGraph.Of(source)).Should().BeEmpty();
            spells[1].HeldTargetsForChange().Slots.Single().Single().StackObject.Should().Be(spells[0].Id);

            var counters = new List<SpellCounteredEvent>();
            copy.Game.Services.EventBus.Subscribe<SpellCounteredEvent>(counters.Add);
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            counters.Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(spells[0]);
            copy.Game.Players[2].LifeTotal.Should().Be(20);
            copy.State.CardMap[shock.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            copy.State.CardMap[response.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            view.Count.Should().Be(0);
            live.Services.Stack.Count.Should().Be(2);
        }

        await live.ResolveAsync();
        live.Carol.LifeTotal.Should().Be(20);
        live.Alice.Zones.Graveyard.GetCards().Should().Contain(shock);
        live.Bob.Zones.Graveyard.GetCards().Should().Contain(response);
    }
}
