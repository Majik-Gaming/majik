using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tests.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Game;

/// <summary>
/// #3914 — turning a face-down permanent face up is a special action (CR 116.2b, 701.40b, 708.7): taken any
/// time its controller has priority, paid for, and done at once; it uses no stack, nothing can be done in
/// response, and the abilities that trigger when it is turned face up still trigger (CR 708.8). Every way a
/// permanent is put onto the battlefield face down today (manifest, manifest dread, cloak) is turned up this way.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnFaceUpTests
{
    private static IEnumerable<TurnFaceUp> Offered(TestGame game, Permanent faceDown, Player? self = null)
    {
        var context = game.Context(self ?? game.Alice);
        return TurnFaceUp.Offered(faceDown, context, new ManaAvailability(PaymentContext.For(context.Self)));
    }

    // ── Every way to be face down ───────────────────────────────────────

    [Theory]
    [MemberData(nameof(FaceDownStandInTests.WaysToBeFaceDown), MemberType = typeof(FaceDownStandInTests))]
    public async Task ItIsTurnedFaceUpForItsManaCost_AtOnce_WithNothingOnTheStack(string how)
    {
        using var game = FaceDownStandInTests.WithOnTop("Grizzly Bears", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, how);
        var bears = (Permanent)SeatCardView.RepresentedCard(faceDown);
        var wasKnownAs = faceDown.FaceDownId!.Value;
        var sickness = faceDown.HasSummoningSickness;
        var onTheStack = game.Record<StackObjectAddedEvent>();
        var turned = game.Record<PermanentTurnedFaceUp>();
        var moved = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "1G");

        // CR 116.2b — a special action, no ability the permanent has.
        faceDown.Abilities.OfType<IActivatedAbility>().Should().BeEmpty();
        faceDown.TurnUpManaCost.Should().Be("{1}{G}");
        Offered(game, faceDown).Should().ContainSingle().Which.Cost.Should().Be("{1}{G}");

        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();

        // Face up before anyone could act: nothing was put on the stack, nothing is waiting to resolve.
        onTheStack.Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(0);
        game.Alice.ManaPool.Total.Should().Be(0, "the mana cost was paid");
        bears.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(bears);
        bears.IsFaceDown.Should().BeFalse();
        // CR 708.8 — the same permanent, not an entry: no move, and the event names both ids.
        moved.Should().BeEmpty();
        bears.Ref.Should().Be(faceDown.Ref);
        bears.HasSummoningSickness.Should().Be(sickness);
        var tellsOfIt = turned.Should().ContainSingle().Which;
        tellsOfIt.Permanent.Should().BeSameAs(bears);
        tellsOfIt.FaceDownId.Should().Be(wasKnownAs);
        tellsOfIt.CardId.Should().Be(bears.InstanceId);
    }

    // ── It happens once, and only when it can be paid ───────────────────

    [Fact]
    public async Task ItCannotBeTurnedUpTwice_AndAStaleSecondTrySpendsNothing()
    {
        using var game = FaceDownStandInTests.WithOnTop("Grizzly Bears", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        game.AddMana(game.Alice, "1G");
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();

        game.AddMana(game.Alice, "1G");
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse(
            "the object that was offered is a face-up permanent now (the gate found the second activation resolved to nothing and still paid, #3914)");
        game.Alice.ManaPool.Total.Should().Be(2, "nothing was spent on the stale submission");
    }

    [Fact]
    public async Task ACardThatIsNoCreatureCard_CannotBeTurnedUp()
    {
        using var game = FaceDownStandInTests.WithOnTop("Mountain", "Grizzly Bears");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        game.AddMana(game.Alice, "RRRR");

        SeatCardView.RepresentedCard(faceDown).Name.Should().Be("Mountain");
        faceDown.TurnUpManaCost.Should().BeNull("CR 701.40b — only a creature card has the cost to turn it up");
        Offered(game, faceDown).Should().BeEmpty();
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(4);
        faceDown.IsFaceDown.Should().BeTrue("it stays a face-down 2/2 until an effect turns it up");
    }

    [Fact]
    public async Task ItIsOfferedOnlyWhenTheCostCanBePaid()
    {
        using var game = FaceDownStandInTests.WithOnTop("Grizzly Bears", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        game.AddMana(game.Alice, "1");

        Offered(game, faceDown).Should().BeEmpty("{1}{G} cannot be paid with {1}");
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
        faceDown.IsFaceDown.Should().BeTrue();

        game.AddMana(game.Alice, "G");
        Offered(game, faceDown).Should().ContainSingle();
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("{0}", true)]
    [InlineData("{X}", true)]
    [InlineData("{G}", false)]
    public async Task AnEmptyPoolCanPayZeroButNotAnAbsentManaCost(string cost, bool payable)
    {
        using var game = new TestGame();
        var card = new Creature("Hidden creature", cost, 1, 1);
        game.Place(game.Alice, card, ZoneType.Library);
        Permanent hidden;
        using (game.Game.EnterScope()) hidden = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        Offered(game, hidden).Any().Should().Be(payable);
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(hidden))).Should().Be(payable);
        hidden.IsFaceDown.Should().Be(!payable);
    }

    [Fact]
    public async Task AnEffectTurnsItUpWithoutPayingItsCostAndPublishesOnce()
    {
        using var game = FaceDownStandInTests.WithOnTop("Kalonian Tusker", "Mountain");
        var hidden = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        hidden.ClearSummoningSickness();
        var turned = game.Record<PermanentTurnedFaceUp>();
        var creature = hidden.TryTurnFaceUp()!;
        hidden.TryTurnFaceUp().Should().BeNull();
        turned.Should().ContainSingle().Which.Permanent.Should().BeSameAs(creature);
        creature.HasSummoningSickness.Should().BeFalse();
    }

    // ── Timing: priority, not the sorcery window (CR 116.2b) ────────────

    [Fact]
    public async Task ItIsOfferedAtPriorityOnAnOpponentsTurn_WithASpellOnTheStack()
    {
        using var game = FaceDownStandInTests.WithOnTop("Grizzly Bears", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        game.PushSpell(game.Bob, new Sorcery("Opposing Spell", "{R}"));
        game.Services.Stack.Count.Should().Be(1);
        game.AddMana(game.Alice, "1G");

        // Not her turn, not a main phase with an empty stack: activated abilities of that speed are not offered.
        game.Context(game.Alice).ActivePlayer.Should().BeSameAs(game.Bob);
        Offered(game, faceDown).Should().ContainSingle();

        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(1, "the opposing spell is still the only thing on the stack: no entry was added");
        SeatCardView.RepresentedCard(faceDown).As<Permanent>().IsFaceDown.Should().BeFalse();
    }

    [Fact]
    public async Task ItIsOnlyTheControllersToTurnUp()
    {
        using var game = FaceDownStandInTests.WithOnTop("Grizzly Bears", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        game.AddMana(game.Bob, "1G");

        Offered(game, faceDown, game.Bob).Should().BeEmpty("CR 708.5 — only its controller may look at it, let alone turn it up");
        (await game.ActAsync(game.Bob, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse();
        game.Bob.ManaPool.Total.Should().Be(2);
    }

    [Fact]
    public async Task InResponseToRemoval_ItIsTheSamePermanent_AndTheSpellStillTargetsIt()
    {
        // A face-down 2/2 would die to Shock; turned up in response it is a 3/3 that survives it. The spell
        // still has its target: it is the same object (CR 708.8), and no player can respond to the turning up.
        using var game = FaceDownStandInTests.WithOnTop("Kalonian Tusker", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        var tusker = (Creature)SeatCardView.RepresentedCard(faceDown);
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, shock, faceDown)).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(1);

        game.AddMana(game.Alice, "GG");
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(1, "the Shock alone: turning up used no stack");

        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        tusker.Zone.Should().Be(ZoneType.Battlefield, "a 3/3 survives 2 damage");
        tusker.MarkedDamage.Should().Be(2, "the Shock resolved against the permanent that was turned up");
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(shock);
    }

    [Fact]
    public async Task WhoControlsItNow_IsTheOnlyOneWhoMayTurnItUp_AmongThreeSeats()
    {
        // CR 708.5 — whoever controls a face-down permanent may look at it, and only they may turn it up.
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Mountain"]), bob: new(), carol: new());
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "manifest");
        // A control change (CR 110.2), as a control effect leaves it: the permanent is among Bob's.
        faceDown.ChangeController(game.Bob);
        game.Alice.Zones.Battlefield.RemoveCard(faceDown);
        game.Bob.Zones.Battlefield.AddCard(faceDown);
        faceDown.Controller.Should().BeSameAs(game.Bob, "Bob took it");
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Bob, "1G");
        game.AddMana(game.Carol, "1G");

        Offered(game, faceDown, game.Alice).Should().BeEmpty("it is no longer hers: her offer is stale");
        Offered(game, faceDown, game.Carol).Should().BeEmpty();
        Offered(game, faceDown, game.Bob).Should().ContainSingle();
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse();
        (await game.ActAsync(game.Carol, new PriorityAction.TurnFaceUp(faceDown))).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
        game.Carol.ManaPool.Total.Should().Be(2);

        (await game.ActAsync(game.Bob, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();
        game.Bob.Zones.Battlefield.GetCards().Should().Contain(SeatCardView.RepresentedCard(faceDown));
        SeatCardView.RepresentedCard(faceDown).Controller.Should().BeSameAs(game.Bob, "the same permanent: still under Bob's control (CR 708.8)");
        game.Bob.ManaPool.Total.Should().Be(0);
    }

    // ── It keeps what the permanent has (CR 708.8) ──────────────────────

    [Fact]
    public async Task ItKeepsItsCounters_ItsDamageAndWhatIsAttachedToIt()
    {
        using var game = FaceDownStandInTests.WithOnTop("Kalonian Tusker", "Mountain");
        var faceDown = await FaceDownStandInTests.FaceDownAsync(game, "cloak");
        var worn = faceDown.Attachments.ToList();
        worn.Should().NotBeEmpty("Cryptic Coat equips the cloaked creature");
        Majik.Core.Services.CountersService.Add(faceDown, Majik.Core.Counters.CounterType.PlusOnePlusOne);
        faceDown.Tap();
        game.AddMana(game.Alice, "GG");

        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();

        var tusker = (Creature)SeatCardView.RepresentedCard(faceDown);
        tusker.IsTapped.Should().BeTrue("a tapped permanent stays tapped (CR 708.8)");
        tusker.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(1);
        tusker.Attachments.Should().BeEquivalentTo(worn);
    }

    // ── "When this is turned face up" still triggers (CR 708.8) ─────────

    [Fact]
    public async Task AnAbilityThatTriggersWhenItIsTurnedFaceUp_Triggers_AfterTheActionAndBeforeAnyonesPriority()
    {
        // The permanent's own printed triggers are #6082's (its registrations while face up); this is the
        // action's part: the event is there for any "whenever a permanent is turned face up".
        using var game = new TestGame();
        var watcher = new Creature("Unmasked Watcher", "{1}{G}", 2, 2);
        watcher.SetOwner(game.Alice);
        var gain = new TriggeredAbility(
            watcher, game.Alice,
            new EventTriggerCondition<PermanentTurnedFaceUp>((_, _) => true),
            effects: [new Effect("gain 3 life", () => game.Alice.GainLife(3))],
            activeZones: [ZoneType.Battlefield]);
        watcher.AddAbility(gain);
        game.Place(game.Alice, watcher, ZoneType.Battlefield);
        game.Services.Triggers.BindCard(watcher);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        Permanent faceDown;
        using (game.Game.EnterScope()) faceDown = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        game.Services.Stack.Count.Should().Be(0);
        game.AddMana(game.Alice, "1G");
        var life = game.Alice.LifeTotal;

        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(faceDown))).Should().BeTrue();

        game.Services.Triggers.PendingCount.Should().Be(1, "it triggered; it goes on the stack before anyone gets priority (CR 117.5)");
        game.Alice.LifeTotal.Should().Be(life, "the trigger has not resolved: it is not part of the special action");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(life + 3);
    }
}
