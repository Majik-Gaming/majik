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
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public class DividedSpellForkTests
{
    [Fact]
    [StackWitness(typeof(Spell))]
    public async Task ArcLightning_ResolvesAnnouncedSharesInTheFork()
    {
        using var live = new TestGame(carol: new());
        var card = live.Place(live.Alice, "Arc Lightning", ZoneType.Hand);
        live.AddMana(live.Alice, "2R");
        live.Script(live.Alice).QueueTargets([live.Bob, live.Carol]);
        live.Script(live.Alice).QueueDamageDivision(1, 2);
        (await live.CastAsync(live.Alice, card)).Should().BeTrue();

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

    [Fact]
    public async Task ModalSpell_KeepsBothChoicesAndTheBounceSlot()
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Carol, "Grizzly Bears");
        var draw = live.Place(live.Alice, "Island", ZoneType.Library);
        var command = live.Place(live.Alice, "Cryptic Command", ZoneType.Hand);
        live.AddMana(live.Alice, "1UUU");
        live.Script(live.Alice).QueueModes([3, 1]);
        (await live.CastAsync(live.Alice, command, bear)).Should().BeTrue();

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var spell = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
        spell.Program!.Modes.Should().Equal(3, 1);
        spell.HeldTargetsForChange().Slots[1].Should().ContainSingle()
            .Which.Chosen.Should().BeSameAs(copy.State.CardMap[bear.InstanceId]);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.CardMap[bear.InstanceId].Zone.Should().Be(ZoneType.Hand);
        copy.State.CardMap[draw.InstanceId].Zone.Should().Be(ZoneType.Hand);
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5625")]
    public async Task ModalSpell_ExecutesInPrintedOrder()
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Carol, "Grizzly Bears");
        var draw = live.Place(live.Alice, "Island", ZoneType.Library);
        var command = live.Place(live.Alice, "Cryptic Command", ZoneType.Hand);
        live.AddMana(live.Alice, "1UUU");
        live.Script(live.Alice).QueueModes([3, 1]);
        (await live.CastAsync(live.Alice, command, bear)).Should().BeTrue();

        var zoneAtDraw = new List<ZoneType>();
        live.Services.EventBus.Subscribe<CardDrawnEvent>(drawn =>
        {
            if (ReferenceEquals(drawn.Card, draw)) zoneAtDraw.Add(bear.Zone);
        });
        await live.ResolveAsync();

        zoneAtDraw.Should().ContainSingle().Which.Should().Be(ZoneType.Hand,
            "the bounce is printed before the draw (CR 608.2c)");
    }

    [Fact]
    public async Task KickerAndX_ResolveWithTheirOwnPaidValues()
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

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var spells = copy.Game.Services.Stack.GetAll().Cast<Spell>().ToArray();
        spells[0].ChosenX.Should().Be(3);
        spells[1].WasKicked.Should().BeTrue();
        spells[1].TimesKicked.Should().Be(1);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.PlayerFor(live.Carol).LifeTotal.Should().Be(17);
        using (copy.Game.EnterScope())
            ((Permanent)copy.State.CardMap[bear.InstanceId]).GetEffectivePower().Should().Be(6);
        copy.State.PlayerFor(live.Alice).ManaPool.Total.Should().Be(0);
        copy.State.PlayerFor(live.Bob).ManaPool.Total.Should().Be(0);
        live.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task GiftRecipient_IsMappedAndTheGiftIsDeliveredOnce()
    {
        using var live = new TestGame(carol: new());
        var bear = live.Place(live.Bob, "Grizzly Bears");
        var maw = live.Place(live.Alice, "Into the Flood Maw", ZoneType.Hand);
        live.Script(live.Alice).QueueGiftRecipient(live.Carol);
        live.AddMana(live.Alice, "U");
        (await live.CastAsync(live.Alice, maw, bear)).Should().BeTrue(
            string.Join("; ", live.Script(live.Alice).ActionsReversed));
        Assert.IsType<Spell>(live.Services.Stack.Top).GiftRecipient.Should().BeSameAs(live.Carol);

        var copy = StackForkKnownGapsTests.Fork(live.Game);
        var restored = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
        var recipient = copy.State.PlayerFor(live.Carol);
        restored.GiftRecipient.Should().BeSameAs(recipient);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();

        copy.State.CardMap[bear.InstanceId].Zone.Should().Be(ZoneType.Hand);
        recipient.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Fish");
        bear.Zone.Should().Be(ZoneType.Battlefield);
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
    public async Task TargetOutsideSelectedSeats_IsReportedWithoutRetainingThePlayer()
    {
        using var live = new TestGame(carol: new());
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, live.Carol)).Should().BeTrue();

        var (copy, state) = GameBuilder.BuildCopy([live.Alice, live.Bob], live.Services.Stack);

        state.StackCopyIssues.Should().Equal(new StackCopyIssue(0, live.Services.Stack.TopEntryId!.Value,
            StackCopyKind.Spell, StackCopyReason.MissingSpellProgram | StackCopyReason.UnmappedOperand));
        state.IncompleteStackEntryCount.Should().Be(1);
        GameGraph.Of(copy).SharedWith(GameGraph.Of(live.Game)).Should().BeEmpty();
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
