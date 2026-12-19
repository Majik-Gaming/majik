using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4014 — CR 601.2b, 601.2f-h, in real games with the cards cast: the cost a
/// card prints as "As an additional cost to cast this spell, …" is paid when
/// the spell is cast, and the spell cannot be cast when the cost cannot be paid
/// (CR 601.2g). One test per cost kind: sacrifice, discard (one card, chosen),
/// discard N, discard or pay life, pay X life (Toxic Deluge, Yawgmoth's 75),
/// exile from the graveyard, reveal or pay mana, return a permanent.
/// </summary>
public partial class FactorySpellsInAGameTests
{
    /// <summary>Each choice prompt Alice sees: its candidates' names, sorted,
    /// then its label.</summary>
    private static List<string> ChoicePrompts(Table t)
    {
        var seen = new List<string>();
        t.Observe = p =>
        {
            if (p.PlayerId != t.Alice.Id || p.ChoiceView is null || p.Candidates is not { Count: > 0 } cards) return;
            var names = cards.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal);
            lock (seen) seen.Add($"{string.Join(",", names)} ({p.Label})");
        };
        return seen;
    }

    // Village Rites: "As an additional cost to cast this spell, sacrifice a
    // creature. Draw two cards."
    [Fact]
    public async Task VillageRites_SacrificesACreatureAsItIsCast()
    {
        var alice = new Seat { Hand = ["Village Rites"], Battlefield = ["Grizzly Bears"], Lands = [CardSubtype.Swamp] };
        var t = Build(alice, new Seat());

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Village Rites", () => true));

        t.Find(t.Alice, "Grizzly Bears", ZoneType.Graveyard).Should().NotBeNull("the creature paid the additional cost");
        t.Find(t.Alice, "Village Rites", ZoneType.Graveyard).Should().NotBeNull("and the spell resolved");
    }

    [Fact]
    public async Task VillageRites_CannotBeCast_WithNoCreatureToSacrifice()
    {
        var alice = new Seat { Hand = ["Village Rites"], Lands = [CardSubtype.Swamp] };
        var t = Build(alice, new Seat());
        var cast = new Step(true, "Village Rites", () => true) { Expected = false };

        var done = await Play(t, alice, new Seat(), 1, 0, cast);

        done.Should().NotContain(cast, "the cost cannot be paid, so the spell is not offered (CR 601.2g)");
        t.Find(t.Alice, "Village Rites", ZoneType.Hand).Should().NotBeNull();
    }

    // Bone Splinters: "As an additional cost to cast this spell, sacrifice a
    // creature. Destroy target creature." Alice gives up her own creature,
    // and Bob's is destroyed.
    [Fact]
    public async Task BoneSplinters_SacrificesACreature_AndDestroysTheTarget()
    {
        var alice = new Seat { Hand = ["Bone Splinters"], Battlefield = ["Grizzly Bears"], Lands = [CardSubtype.Swamp] };
        var bob = new Seat { Battlefield = ["Memnite"] };
        var t = Build(alice, bob);

        await Play(t, alice, bob, 1, 0, new Step(true, "Bone Splinters", () => true) { Targets = ["Memnite"] });

        t.Find(t.Alice, "Grizzly Bears", ZoneType.Graveyard).Should().NotBeNull("the creature paid the additional cost");
        t.Find(t.Bob, "Memnite", ZoneType.Graveyard).Should().NotBeNull("and the target was destroyed");
    }

    // Thrill of Possibility: "As an additional cost to cast this spell, discard
    // a card. Draw two cards." Alice chooses which card.
    [Fact]
    public async Task ThrillOfPossibility_AsksWhichCardToDiscard_AndDiscardsTheChosenOne()
    {
        var alice = new Seat
        {
            Hand = ["Thrill of Possibility", "Lightning Bolt", "Memnite"],
            Lands = [CardSubtype.Mountain, CardSubtype.Mountain], Picks = ["Memnite"],
        };
        var t = Build(alice, new Seat());
        var asked = ChoicePrompts(t);

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Thrill of Possibility", () => true));

        asked.Should().Contain(a => a.Contains("Lightning Bolt,Memnite,") && a.Contains("(Choose a card to discard"),
            "every other card in hand is offered (the opening hand adds Wastes): " + string.Join(" | ", asked));
        t.Find(t.Alice, "Memnite", ZoneType.Graveyard).Should().NotBeNull("the chosen card paid the cost");
        t.Find(t.Alice, "Lightning Bolt", ZoneType.Hand).Should().NotBeNull("the other stays");
    }

    // Cathartic Reunion: "As an additional cost to cast this spell, discard
    // two cards. Draw three cards."
    [Fact]
    public async Task CatharticReunion_DiscardsTheTwoChosenCards()
    {
        var alice = new Seat
        {
            Hand = ["Cathartic Reunion", "Lightning Bolt", "Memnite", "Ornithopter"],
            Lands = [CardSubtype.Mountain, CardSubtype.Mountain], Picks = ["Memnite", "Ornithopter"],
        };
        var t = Build(alice, new Seat());

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Cathartic Reunion", () => true));

        t.Find(t.Alice, "Memnite", ZoneType.Graveyard).Should().NotBeNull();
        t.Find(t.Alice, "Ornithopter", ZoneType.Graveyard).Should().NotBeNull();
        t.Find(t.Alice, "Lightning Bolt", ZoneType.Hand).Should().NotBeNull("only the two chosen cards are discarded");
    }

    [Theory]
    [InlineData("Thrill of Possibility", 1, false)]
    [InlineData("Thrill of Possibility", 1, true)]
    [InlineData("Tormenting Voice", 1, false)]
    [InlineData("Tormenting Voice", 1, true)]
    [InlineData("Cathartic Reunion", 2, false)]
    [InlineData("Cathartic Reunion", 2, true)]
    [Validates("Thrill of Possibility", 1)]
    [Validates("Thrill of Possibility", 2)]
    [Validates("Tormenting Voice", 1)]
    [Validates("Tormenting Voice", 2)]
    [Validates("Cathartic Reunion", 1)]
    [Validates("Cathartic Reunion", 2)]
    public async Task DiscardAndDrawSpell_PaysTheDiscardBeforeItsDrawCanResolve(string name, int discardCount, bool countered)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var kept = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var discarded = new[] { "Memnite", "Ornithopter" }.Take(discardCount)
            .Select(card => game.Place(game.Alice, card, ZoneType.Hand)).ToArray();
        game.Script(game.Alice).QueueChoice(_ => discarded);
        var drawCount = discardCount + 1;
        var librarySize = drawCount + 1;
        for (var i = 0; i < librarySize; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var draws = game.Record<CardDrawnEvent>();

        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Stack);
        discarded.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard, "CR 601.2h: the spell is paid for as it is cast");
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(kept);
        draws.Should().BeEmpty();

        if (countered)
        {
            var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
            game.AddMana(game.Bob, "UU");
            (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        }
        await game.ResolveAsync();

        var drawn = countered ? 0 : drawCount;
        draws.Should().HaveCount(drawn);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(1 + drawn).And.Contain(kept);
        game.Alice.Zones.Library.Count.Should().Be(librarySize - drawn);
        discarded.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard, "CR 701.6b: countering a spell does not refund its costs");
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // Bitter Triumph: "As an additional cost to cast this spell, discard a card
    // or pay 3 life. Destroy target creature or planeswalker." With cards in
    // hand, the cost discards one. (Which mode is not asked yet: #4015.)
    [Fact]
    public async Task BitterTriumph_DiscardsACard_ToPayTheCost()
    {
        var alice = new Seat { Hand = ["Bitter Triumph"], Lands = [CardSubtype.Swamp, CardSubtype.Swamp] };
        var bob = new Seat { Battlefield = ["Grizzly Bears"] };
        var t = Build(alice, bob);

        await Play(t, alice, bob, 1, 0, new Step(true, "Bitter Triumph", () => true) { Targets = ["Grizzly Bears"] });

        t.Find(t.Alice, "Wastes", ZoneType.Graveyard).Should().NotBeNull("a card from hand paid the additional cost");
        t.Alice.LifeTotal.Should().Be(20, "so no life was paid");
        t.Find(t.Bob, "Grizzly Bears", ZoneType.Graveyard).Should().NotBeNull();
    }

    // Toxic Deluge (Yawgmoth sideboard): "As an additional cost to cast this
    // spell, pay X life. All creatures get -X/-X until end of turn."
    [Fact]
    public async Task ToxicDeluge_PaysXLife()
    {
        var alice = new Seat { Hand = ["Toxic Deluge"], Lands = [CardSubtype.Swamp, CardSubtype.Swamp, CardSubtype.Swamp] };
        var bob = new Seat { Battlefield = ["Grizzly Bears"] };
        var t = Build(alice, bob);

        await Play(t, alice, bob, 1, 0, new Step(true, "Toxic Deluge", () => true) { Xs = [2] });

        t.Alice.LifeTotal.Should().Be(18, "X = 2 life paid the additional cost");
        t.Find(t.Bob, "Grizzly Bears", ZoneType.Graveyard).Should().NotBeNull("-2/-2 kills it");
    }

    // Abhorrent Oculus: "As an additional cost to cast this spell, exile six
    // cards from your graveyard." A creature spell: its definition is the cost.
    [Fact]
    public async Task AbhorrentOculus_ExilesSixCardsFromTheGraveyard()
    {
        var alice = new Seat
        {
            Hand = ["Abhorrent Oculus"], Graveyard = ["Memnite", "Memnite", "Memnite", "Ornithopter", "Ornithopter", "Ornithopter", "Lightning Bolt"],
            Lands = [CardSubtype.Island, CardSubtype.Island, CardSubtype.Island],
        };
        var t = Build(alice, new Seat());

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Abhorrent Oculus", () => true));

        t.Find(t.Alice, "Abhorrent Oculus", ZoneType.Battlefield).Should().NotBeNull();
        t.Alice.Zones.Graveyard.GetCards().Count().Should().Be(1, "six of the seven cards were exiled");
        t.Alice.Zones.Exile.GetCards().Count().Should().Be(6);
    }

    [Fact]
    public async Task AbhorrentOculus_CannotBeCast_WithFiveCardsInTheGraveyard()
    {
        var alice = new Seat
        {
            Hand = ["Abhorrent Oculus"], Graveyard = ["Memnite", "Memnite", "Memnite", "Ornithopter", "Ornithopter"],
            Lands = [CardSubtype.Island, CardSubtype.Island, CardSubtype.Island],
        };
        var t = Build(alice, new Seat());
        var cast = new Step(true, "Abhorrent Oculus", () => true) { Expected = false };

        var done = await Play(t, alice, new Seat(), 1, 0, cast);

        done.Should().NotContain(cast, "six cards cannot be exiled from five (CR 601.2g)");
        t.Find(t.Alice, "Abhorrent Oculus", ZoneType.Hand).Should().NotBeNull();
    }

    // Silvergill Adept: "As an additional cost to cast this spell, reveal a
    // Merfolk card from your hand or pay {3}."
    [Fact]
    public async Task SilvergillAdept_RevealsAMerfolkCard_AndIsCastForItsManaCost()
    {
        var alice = new Seat { Hand = ["Silvergill Adept", "Lord of Atlantis"], Lands = [CardSubtype.Island, CardSubtype.Island] };
        var t = Build(alice, new Seat());

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Silvergill Adept", () => true));

        t.Find(t.Alice, "Silvergill Adept", ZoneType.Battlefield).Should().NotBeNull();
        t.Find(t.Alice, "Lord of Atlantis", ZoneType.Hand).Should().NotBeNull("a revealed card stays in hand");
    }

    [Fact]
    public async Task SilvergillAdept_CannotBeCast_WithNoMerfolkAndOnlyItsManaCost()
    {
        var alice = new Seat { Hand = ["Silvergill Adept", "Memnite"], Lands = [CardSubtype.Island, CardSubtype.Island] };
        var t = Build(alice, new Seat());
        var cast = new Step(true, "Silvergill Adept", () => true) { Expected = false };

        var done = await Play(t, alice, new Seat(), 1, 0, cast);

        done.Should().NotContain(cast, "with no Merfolk to reveal the {3} must be paid too (CR 601.2g)");
    }

    // Fear of Isolation: "As an additional cost to cast this spell, return a
    // permanent you control to its owner's hand."
    [Fact]
    public async Task FearOfIsolation_ReturnsAPermanentToItsOwnersHand()
    {
        var alice = new Seat { Hand = ["Fear of Isolation"], Battlefield = ["Memnite"], Lands = [CardSubtype.Island, CardSubtype.Island] };
        var t = Build(alice, new Seat());

        await Play(t, alice, new Seat(), 1, 0, new Step(true, "Fear of Isolation", () => true));

        t.Find(t.Alice, "Fear of Isolation", ZoneType.Battlefield).Should().NotBeNull();
        t.Find(t.Alice, "Memnite", ZoneType.Hand).Should().NotBeNull("Memnite was returned to pay the cost");
    }
}
