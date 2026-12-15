using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Narset, Parter of Veils — Legendary Planeswalker {1}{U}{U},
/// loyalty 5 (CR 117.1a printed static + CR 606 loyalty abilities).
///
/// Covers:
/// - Identity / subtype / loyalty / dispatcher routing.
/// - -2: top-4 peek picks the first noncreature/nonland and bottoms
///   the rest in random order.
/// </summary>
[Collection(nameof(StaticRegistryCollection))]
public class NarsetParterOfVeilsTests : IDisposable
{
    private readonly Player _alice = new("Alice", 20);

    public NarsetParterOfVeilsTests()
    {
        GameRandomRegistry.Clear();
    }

    public void Dispose()
    {
        GameRandomRegistry.Clear();
    }

    // -----------------------------------------------------------------------
    // Identity / dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Narset_HasCorrectIdentity_AndLoyalty5_AndNarsetSubtype()
    {
        var narset = NarsetParterOfVeilsFactory.Create(_alice);

        narset.Name.Should().Be("Narset, Parter of Veils");
        narset.ManaCost.Should().Be("{1}{U}{U}");
        narset.HasType(CardType.Planeswalker).Should().BeTrue();
        narset.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        narset.HasSubtype(CardSubtype.Narset).Should().BeTrue();
        narset.StartingLoyalty.Should().Be(5);
        narset.Loyalty.Should().Be(5);
        narset.Owner.Should().BeSameAs(_alice);
        narset.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_RoutesNarsetParterOfVeils_ToFactory()
    {
        var card = NamedCardFactory.Create("Narset, Parter of Veils", _alice);

        card.Should().BeOfType<Planeswalker>();
        card.Name.Should().Be("Narset, Parter of Veils");
        ((Planeswalker)card).StartingLoyalty.Should().Be(5);
        card.HasSubtype(CardSubtype.Narset).Should().BeTrue();
    }

    [Fact]
    public void Narset_HasMinus2_LoyaltyAbility()
    {
        var narset = NarsetParterOfVeilsFactory.Create(_alice);

        var loyaltyAbilities = narset.Abilities.OfType<LoyaltyAbility>().ToList();
        loyaltyAbilities.Should().HaveCount(1);
        loyaltyAbilities.Should().Contain(la => la.LoyaltyChange == -2);
    }

    // -----------------------------------------------------------------------
    // -2: peek top 4, grab noncreature/nonland, rest to bottom in random order
    // -----------------------------------------------------------------------

    [Fact]
    public void NarsetMinus2_PicksFirstNoncreatureNonlandFromTop4_AndBottomsTheRest()
    {
        // Top 4: Forest, Bear, Counterspell, Ornithopter
        // Eligible noncreature/nonland: Counterspell (first match)
        // Remaining to bottom (random order): Forest, Bear, Ornithopter
        var forest = new Land("Forest");
        var bear = new Creature("Bear", "1G", 2, 2);
        var counter = new Instant("Counterspell", "UU");
        var ornithopter = new Artifact("Ornithopter", "0");
        var deeperCard = new Land("Plains"); // already on bottom

        foreach (var c in new ICard[] { forest, bear, counter, ornithopter, deeperCard })
        {
            c.SetOwner(_alice);
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        // Deterministic RNG so test is stable.
        GameRandomRegistry.Set(_alice, new GameRandom(seed: 42));

        var narset = NarsetParterOfVeilsFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(narset);

        narset.Abilities.OfType<LoyaltyAbility>().Single(la => la.LoyaltyChange == -2).Activate();

        // Counterspell went to hand.
        _alice.Zones.Hand.GetCards().Should().Contain(counter);
        counter.Zone.Should().Be(ZoneType.Hand);

        // Library no longer contains Counterspell.
        _alice.Zones.Library.GetCards().Should().NotContain(counter);

        // Forest, Bear, Ornithopter still in library (now at bottom) along
        // with the original bottom card (Plains stays where it was, since
        // we only peeked at the top 4).
        var libCards = _alice.Zones.Library.GetCards().ToList();
        libCards.Should().HaveCount(4);
        libCards.Should().Contain(new ICard[] { forest, bear, ornithopter, deeperCard });

        // Plains should remain at its original position (deepest was Plains
        // before; after the operation Plains is no longer the deepest since
        // we appended 3 cards beneath it). Confirm Plains is the top of the
        // remaining library (no eligible cards were ahead of it after the
        // 4 originally on top were processed).
        // The original library order was: Forest, Bear, Counter, Ornithopter, Plains.
        // After Counter to hand and Forest/Bear/Ornithopter shuffled to the
        // bottom, Plains is now on top.
        libCards[0].Should().BeSameAs(deeperCard);

        // Loyalty change applied.
        narset.Loyalty.Should().Be(3); // 5 - 2
    }

    [Fact]
    public void NarsetMinus2_NoEligibleCard_LeavesLibrarySize_RemainsOrderedRandomly()
    {
        // Top 4 are all creatures/lands — no eligible card to reveal.
        // Remainder still goes to bottom in random order (per Oracle:
        // "Put the rest on the bottom of your library in a random order"
        // — the "rest" is the whole peek when no reveal happens).
        var top1 = new Creature("Bear", "1G", 2, 2);
        var top2 = new Land("Forest");
        var top3 = new Creature("Wolf", "G", 1, 1);
        var top4 = new Land("Plains");

        foreach (var c in new ICard[] { top1, top2, top3, top4 })
        {
            c.SetOwner(_alice);
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        GameRandomRegistry.Set(_alice, new GameRandom(seed: 7));

        var narset = NarsetParterOfVeilsFactory.Create(_alice);

        narset.Abilities.OfType<LoyaltyAbility>().Single(la => la.LoyaltyChange == -2).Activate();

        _alice.Zones.Hand.GetCards().Should().BeEmpty();
        _alice.Zones.Library.GetCards().Should().HaveCount(4);
        _alice.Zones.Library.GetCards().Should().BeEquivalentTo(new ICard[] { top1, top2, top3, top4 });
    }

    [Fact]
    public void NarsetMinus2_AgentChoosesWhichEligibleCard_NotJustFirst()
    {
        // Top 4: Counterspell, Lightning Bolt, Bear, Forest.
        // Two eligible noncreature/nonland cards: Counterspell (first) and
        // Lightning Bolt (second). A first-eligible auto-pick would grab
        // Counterspell; the agent instead picks Lightning Bolt — proving the
        // WHICH-card pick is agent-driven, not hard-coded first-eligible.
        var counter = new Instant("Counterspell", "UU");
        var bolt = new Instant("Lightning Bolt", "R");
        var bear = new Creature("Bear", "1G", 2, 2);
        var forest = new Land("Forest");

        foreach (var c in new ICard[] { counter, bolt, bear, forest })
        {
            c.SetOwner(_alice);
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        GameRandomRegistry.Set(_alice, new GameRandom(seed: 99));

        var agent = new ScriptedAgent();
        // Pick the SECOND eligible card (Lightning Bolt).
        agent.QueueFromRevealed((_, eligible) => eligible[1]);
        AgentRegistry.Set(_alice, agent);

        try
        {
            var narset = NarsetParterOfVeilsFactory.Create(_alice);
            _alice.Zones.Battlefield.AddCard(narset);
            narset.Abilities.OfType<LoyaltyAbility>().Single(la => la.LoyaltyChange == -2).Activate();

            // Lightning Bolt went to hand — NOT Counterspell.
            _alice.Zones.Hand.GetCards().Should().Contain(bolt);
            _alice.Zones.Hand.GetCards().Should().NotContain(counter);
            bolt.Zone.Should().Be(ZoneType.Hand);

            // The rest (Counterspell, Bear, Forest) are bottomed.
            _alice.Zones.Library.GetCards().Should().HaveCount(3);
            _alice.Zones.Library.GetCards().Should().Contain(new ICard[] { counter, bear, forest });
            narset.Loyalty.Should().Be(3);
        }
        finally
        {
            AgentRegistry.Clear();
        }
    }

    [Fact]
    public void NarsetMinus2_AgentDeclinesReveal_BottomsAllFourRandomly()
    {
        // Top 4 contains an eligible card, but the agent declines the "may"
        // — nothing goes to hand and all four are bottomed (CR 116.x).
        var counter = new Instant("Counterspell", "UU");
        var bear = new Creature("Bear", "1G", 2, 2);
        var wolf = new Creature("Wolf", "G", 1, 1);
        var forest = new Land("Forest");

        foreach (var c in new ICard[] { counter, bear, wolf, forest })
        {
            c.SetOwner(_alice);
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        GameRandomRegistry.Set(_alice, new GameRandom(seed: 5));

        var agent = new ScriptedAgent();
        agent.QueueFromRevealed((ICard?)null); // decline
        AgentRegistry.Set(_alice, agent);

        try
        {
            var narset = NarsetParterOfVeilsFactory.Create(_alice);
            _alice.Zones.Battlefield.AddCard(narset);
            narset.Abilities.OfType<LoyaltyAbility>().Single(la => la.LoyaltyChange == -2).Activate();

            _alice.Zones.Hand.GetCards().Should().BeEmpty();
            _alice.Zones.Library.GetCards().Should().HaveCount(4);
            _alice.Zones.Library.GetCards().Should().BeEquivalentTo(new ICard[] { counter, bear, wolf, forest });
            narset.Loyalty.Should().Be(3);
        }
        finally
        {
            AgentRegistry.Clear();
        }
    }

    [Fact]
    public void NarsetMinus2_EmptyLibrary_IsCleanNoOp()
    {
        var narset = NarsetParterOfVeilsFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(narset);
        var act = () => narset.Abilities.OfType<LoyaltyAbility>()
            .Single(la => la.LoyaltyChange == -2).Activate();

        act.Should().NotThrow();
        _alice.Zones.Hand.GetCards().Should().BeEmpty();
        _alice.Zones.Library.GetCards().Should().BeEmpty();
        narset.Loyalty.Should().Be(3);
    }
}
