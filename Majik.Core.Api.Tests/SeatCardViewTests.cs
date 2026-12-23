using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 400.2, 401.2-3, 402.3, 406.3, 708.2-6 — what each of three seats
/// may observe of one card, and that the wire says the same.</summary>
[Trait("Category", "Guard")]
public sealed class SeatCardViewTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    private void AssertKnownOnlyTo(ICard card, params Player[] seats)
    {
        foreach (var viewer in _game.Players)
        {
            var view = SeatCardView.Of(viewer, card);
            var expected = seats.Contains(viewer);
            view.MayKnowFace.Should().Be(expected, "{0} and {1}", viewer.Name, card.Name);
            view.TryGetFace(out var face).Should().Be(expected, "{0}", viewer.Name);
            if (expected) face.Name.Should().Be(((Card)SeatCardView.RepresentedCard(card)).PrintedName);
        }
    }

    private void AssertNothingObservable(ICard card, Player viewer)
    {
        var view = SeatCardView.Of(viewer, card);
        view.Name.Should().BeEmpty();
        view.ManaValue.Should().BeNull();
        view.Power.Should().BeNull();
        if (card.Zone is ZoneType.Hand or ZoneType.Library) view.Key.Should().Be(Guid.Empty);
        view.HasType(CardType.Creature).Should().BeFalse();
        view.HasType(CardType.Land).Should().BeFalse();
    }

    // The wire and the view are one judge: same id, and a face exactly where the view knows one.
    private void AssertWireAgrees()
    {
        foreach (var viewer in _game.Players)
        {
            var snapshot = Snapshot(viewer);
            foreach (var owner in _game.Players)
            {
                var seat = snapshot.Players.Single(p => p.Id == owner.Id);
                AssertZone(viewer, owner.Zones.Battlefield.CardsView, seat.Battlefield.Cards);
                AssertZone(viewer, owner.Zones.Exile.CardsView, seat.Exile.Cards);
                var hand = owner.Zones.Hand.CardsView;
                for (var i = 0; i < hand.Count; i++)
                    (seat.Hand.Cards[i].Name != "(hidden)").Should().Be(
                        SeatCardView.Of(viewer, hand[i]).MayKnowFace, "{0}'s view of a hand card", viewer.Name);
            }
        }
    }

    private static void AssertZone(Player viewer, IReadOnlyList<ICard> cards, IReadOnlyList<CardSnapshotDto> dtos)
    {
        dtos.Should().HaveCount(cards.Count);
        for (var i = 0; i < cards.Count; i++)
        {
            var view = SeatCardView.Of(viewer, cards[i]);
            dtos[i].InstanceId.Should().Be(view.Key);
            if (view.IsFaceDown) (dtos[i].FaceDownCard is not null).Should().Be(view.MayKnowFace, viewer.Name);
            else dtos[i].Name.Should().Be(cards[i].Name);
        }
    }

    private GameStateDto Snapshot(Player viewer) => StateSnapshotter.Snapshot(
        Guid.NewGuid(), 1, null, Alice, _game.Players, _game.Services.Stack, viewer);

    [Fact]
    public void AHandCard_IsKnownToItsOwner_AndToWhoeverItIsShown_WhileItIsShown()
    {
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        AssertKnownOnlyTo(bolt, Bob);
        AssertNothingObservable(bolt, Alice);

        using (HandReveals.ShowTo(Carol, [bolt]))
        {
            AssertKnownOnlyTo(bolt, Bob, Carol);
            SeatCardView.Of(Carol, bolt).ManaValue.Should().Be(1);
            AssertWireAgrees();
        }
        AssertKnownOnlyTo(bolt, Bob);

        using (HandReveals.RevealToAll([bolt]))
        {
            AssertKnownOnlyTo(bolt, Alice, Bob, Carol);
            _game.Services.Zones.MoveCard(bolt, ZoneType.Hand, ZoneType.Graveyard);
            AssertKnownOnlyTo(bolt, Alice, Bob, Carol);
            // CR 400.7 — back in hand it is a new object, and the reveal is over.
            _game.Services.Zones.MoveCard(bolt, ZoneType.Graveyard, ZoneType.Hand);
            AssertKnownOnlyTo(bolt, Bob);
        }
    }

    [Fact]
    public void ALibraryCard_IsNobodys_UntilAPlayerLooksAtIt()
    {
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Library);
        AssertKnownOnlyTo(bolt);
        AssertNothingObservable(bolt, Bob);

        using (HiddenZoneReveals.Show([bolt], ZoneType.Library, [Carol]))
            AssertKnownOnlyTo(bolt, Carol);
        AssertKnownOnlyTo(bolt);
    }

    [Theory]
    [InlineData("Courser of Kruphix", true)]
    [InlineData("Bolas's Citadel", false)]
    public void ALibrarysTopCard_IsKnownAsFarAsItIsPlayedRevealed(string permission, bool everyone)
    {
        _game.Place(Bob, permission);
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Library);
        var below = _game.Place(Bob, "Forest", ZoneType.Library);

        AssertKnownOnlyTo(bolt, everyone ? [Alice, Bob, Carol] : [Bob]);
        AssertKnownOnlyTo(below);
    }

    [Fact]
    public void AFaceDownPermanent_IsItsControllers_AndShowsEveryoneA2x2()
    {
        var bears = (Creature)_game.Place(Bob, "Grizzly Bears");
        bears.MarkFaceDown();
        AssertKnownOnlyTo(bears, Bob);

        foreach (var viewer in _game.Players)
        {
            var view = SeatCardView.Of(viewer, bears);
            view.Name.Should().BeEmpty();
            view.ManaValue.Should().Be(0);
            view.Power.Should().Be(2);
            view.Toughness.Should().Be(2);
            view.HasType(CardType.Creature).Should().BeTrue();
        }
        SeatCardView.Of(Alice, bears).Key.Should().NotBe(bears.InstanceId);
        SeatCardView.Of(Bob, bears).Key.Should().Be(bears.InstanceId);
        AssertWireAgrees();
    }

    [Fact]
    public void AFaceDownLand_IsNoLandToAnyone()
    {
        var forest = (Permanent)_game.Place(Bob, "Forest");
        forest.MarkFaceDown();

        foreach (var viewer in _game.Players)
        {
            var view = SeatCardView.Of(viewer, forest);
            view.HasType(CardType.Land).Should().BeFalse();
            view.HasType(CardType.Creature).Should().BeTrue();
        }
        SeatCardView.Of(Bob, forest).TryGetFace(out var face).Should().BeTrue();
        face.HasType(CardType.Land).Should().BeTrue("its controller may look at the card");
    }

    [Fact]
    public void CountersAndPumps_AreCurrentValuesEverySeatSees()
    {
        var bears = (Creature)_game.Place(Bob, "Grizzly Bears");
        bears.MarkFaceDown();
        bears.Counters.Add(CounterType.PlusOnePlusOne, 1);
        _game.Services.Effects.BumpGeneration();

        SeatCardView.Of(Alice, bears).Power.Should().Be(3);
        SeatCardView.Of(Alice, bears).Toughness.Should().Be(3);
    }

    [Fact]
    public void AManifestedCard_IsItsControllers_AndFollowsAChangeOfControl()
    {
        _game.Place(Bob, "Siege Rhino", ZoneType.Library);
        var manifested = ManifestEffect.Resolve(Bob, _game.Services.Zones)!;

        AssertKnownOnlyTo(manifested, Bob);
        // CR 701.40b: a creature card is the face-down permanent itself; Alice knows it by another id.
        SeatCardView.Of(Alice, manifested).Key.Should().NotBe(manifested.InstanceId);
        SeatCardView.Of(Alice, manifested).Name.Should().BeEmpty();
        SeatCardView.Of(Alice, manifested).ManaValue.Should().Be(0);
        SeatCardView.Of(Bob, manifested).TryGetFace(out var face).Should().BeTrue();
        face.ManaValue.Should().Be(4);
        AssertWireAgrees();

        manifested.ChangeController(Carol);

        AssertKnownOnlyTo(manifested, Carol);
        AssertWireAgrees();
    }

    [Fact]
    public void AConcealedDoubleFacedCard_HasAPrintOnlyForItsLooker()
    {
        var card = _game.Place(Bob, "Delver of Secrets", ZoneType.Library);
        _game.Services.Zones.ExileFaceDown(card, ZoneType.Library, [Carol], Carol);
        AssertNothingObservable(card, Alice);
        SeatCardView.Of(Carol, card).TryGetFace(out var face).Should().BeTrue();
        face.Name.Should().Be("Delver of Secrets");
        face.ManaValue.Should().Be(1);
        face.HasType(CardType.Creature).Should().BeTrue();
    }

    [Fact]
    public void ACardExiledFaceDown_IsKnownToItsLookers_AndHasNoCharacteristicsForAnyone()
    {
        var bears = _game.Place(Bob, "Grizzly Bears", ZoneType.Library);
        _game.Services.Zones.ExileFaceDown(bears, ZoneType.Library, [Carol], Carol);

        AssertKnownOnlyTo(bears, Carol);
        foreach (var viewer in _game.Players) AssertNothingObservable(bears, viewer);
        AssertWireAgrees();
    }

    [Fact]
    public void AFaceDownSpell_IsItsControllers()
    {
        var rhino = _game.Place(Bob, "Siege Rhino", ZoneType.Hand);
        var spell = _game.PushSpell(Bob, rhino);
        ((Permanent)rhino).MarkFaceDown();

        foreach (var viewer in _game.Players)
        {
            var view = SeatCardView.Of(viewer, spell);
            view.MayKnowFace.Should().Be(viewer == Bob);
            view.Name.Should().BeEmpty();
            view.ManaValue.Should().Be(0);
            view.HasType(CardType.Creature).Should().BeTrue();
            view.HasType(CardType.Artifact).Should().BeFalse();
        }
    }

    [Theory]
    [InlineData("Forest")]
    [InlineData("Siege Rhino")]
    public void AFaceDownSpell_ShowsTheSameBodyAndUsesTheSpellControllerForItsKey(string name)
    {
        var card = (Permanent)_game.Place(Bob, name, ZoneType.Stack);
        card.MarkFaceDown();
        var spell = new Spells.Spell(card, Carol);
        foreach (var viewer in _game.Players)
        {
            var view = SeatCardView.Of(viewer, spell);
            view.Power.Should().Be(2);
            view.Toughness.Should().Be(2);
            view.MayKnowFace.Should().Be(viewer == Carol);
            (view.Key == card.InstanceId).Should().Be(viewer == Carol);
        }
    }

    [Fact]
    public void ASeatThatLeft_KnowsOnlyWhatIsPublic()
    {
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        var forest = _game.Place(Bob, "Forest", ZoneType.Hand);
        var bears = _game.Place(Bob, "Grizzly Bears", ZoneType.Library);
        _game.Services.Zones.ExileFaceDown(bears, ZoneType.Library, [Carol], Carol);
        using var look = HandReveals.ShowTo(Carol, [forest]);

        using (_game.Game.EnterScope()) Carol.MarkLost();

        using (HandReveals.RevealToAll([bolt]))
        {
            SeatCardView.Of(Carol, bolt).MayKnowFace.Should().BeTrue();
            AssertWireAgrees();
        }
        SeatCardView.Of(Carol, bolt).MayKnowFace.Should().BeFalse("the public reveal has ended");
        SeatCardView.Of(Carol, forest).MayKnowFace.Should().BeFalse();
        var view = SeatCardView.Of(Carol, bears);
        view.MayKnowFace.Should().BeFalse();
        view.Key.Should().NotBe(bears.InstanceId);
    }

    // The flag alone, so the cleanup of CR 800.4a cannot hide a missing check.
    // A game that ends with the loss leaves the library and the permission in place.
    [Fact]
    public void ATopOnlyItsControllerMayLookAt_IsClosedToASeatThatLeft()
    {
        var card = _game.Place(Bob, "Forest", ZoneType.Library);
        var token = new object();
        Rules.ZonePlayPermissions.Add(token, Bob, Rules.LibraryTopPlayPermissions.Permission(Rules.TopPlayFilter.Any));
        try
        {
            AssertKnownOnlyTo(card, Bob);
            Bob.HasLost = true;
            AssertKnownOnlyTo(card);
        }
        finally { Rules.ZonePlayPermissions.Remove(token); }
    }

    [Fact]
    public void AConditionalTopLook_EndsWhenItsConditionFails()
    {
        var card = _game.Place(Bob, "Forest", ZoneType.Library);
        var token = new object();
        var active = true;
        Rules.ZonePlayPermissions.Add(token, Bob, Rules.LibraryTopPlayPermissions.Permission(
            Rules.TopPlayFilter.Any, activeWhile: _ => active));
        try
        {
            AssertKnownOnlyTo(card, Bob);
            active = false;
            AssertKnownOnlyTo(card);
        }
        finally
        {
            Rules.ZonePlayPermissions.Remove(token);
        }
    }

    [Fact]
    public void RepeatedLookups_AllocateNothing()
    {
        _game.Place(Bob, "Courser of Kruphix");
        var top = _game.Place(Bob, "Forest", ZoneType.Library);
        var hidden = _game.Place(Bob, "Grizzly Bears", ZoneType.Hand);
        var exiled = _game.Place(Bob, "Lightning Bolt", ZoneType.Library);
        _game.Services.Zones.ExileFaceDown(exiled, ZoneType.Library, [Carol], Carol);

        bool Read() => SeatCardView.Of(Carol, top).MayKnowFace
            && !SeatCardView.Of(Carol, hidden).MayKnowFace
            && SeatCardView.Of(Carol, exiled).TryGetFace(out var face) && face.ManaValue == 1;

        var wrongResults = 0;
        var allocated = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 100; i++)
                if (!Read()) wrongResults++;
        });

        wrongResults.Should().Be(0);
        allocated.Should().Be(0);
    }

    [Fact]
    public void ACopyOfTheGame_ShowsTheSameAndSharesNoGrant()
    {
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        var bears = (Creature)_game.Place(Bob, "Grizzly Bears");
        bears.MarkFaceDown();
        using var shown = HandReveals.ShowTo(Carol, [bolt]);

        var copy = GameStateCloner.Clone(_game.Players);

        foreach (var viewer in _game.Players)
        {
            var seat = copy.PlayerMap[viewer];
            foreach (var card in new[] { bolt, bears })
            {
                var there = SeatCardView.Of(seat, copy.CardMap[card.InstanceId]);
                var here = SeatCardView.Of(viewer, card);
                there.MayKnowFace.Should().Be(here.MayKnowFace, viewer.Name);
                there.Key.Should().Be(here.Key, viewer.Name);
            }
        }
        using var copyOnly = HandReveals.ShowTo(copy.PlayerMap[Alice], [copy.CardMap[bolt.InstanceId]]);
        SeatCardView.Of(Alice, bolt).MayKnowFace.Should().BeFalse();
    }
}
