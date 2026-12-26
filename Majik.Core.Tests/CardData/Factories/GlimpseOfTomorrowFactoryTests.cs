using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Glimpse of Tomorrow (Zendikar, {3}{R}, Sorcery).
///
/// Covers:
/// - Identity (name, type, cost, colour).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - <see cref="GlimpseOfTomorrowFactory.Resolve"/>:
///   * counts permanents controlled before bulk-move.
///   * shuffles them into the library.
///   * reveals top of library until N nonland permanent cards are seen.
///   * those re-enter the battlefield; the others stay in the library.
/// </summary>
[Trait("Color", "R")]
public class GlimpseOfTomorrowFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Identity_NameTypeCost_Sorcery_Red()
    {
        var card = GlimpseOfTomorrowFactory.Create(_alice);

        card.Name.Should().Be("Glimpse of Tomorrow");
        // CR 202.1a — no printed mana cost (Scryfall mana_cost == ""); the
        // first-class no-mana-cost shape. Only castable via Suspend / cascade.
        card.ManaCost.Should().BeEmpty();
        card.ManaCostValue.TotalValue.Should().Be(0);
        card.HasType(CardType.Sorcery).Should().BeTrue();
        // CR 105.2 / 202.2c — still RED via a colour indicator (no mana cost
        // to derive colour from). Scryfall reports colors == ["R"].
        CardColors.GetColors(card).Should().Contain(ManaColor.Red);
        card.RestrictedCastZones.Should().Contain(ZoneType.Hand,
            "no printed mana cost — uncastable from hand for its mana cost (CR 601.2a).");
        card.Should().BeOfType<Sorcery>();
    }
    [Fact]
    public void SpellDefinition_NoTargets_NoX()
    {
        var def = GlimpseOfTomorrowFactory.BuildSpellDefinition(_alice);
        def.HasVariableX.Should().BeFalse();
        def.TargetRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task Resolve_BulkMovesPermanentsIntoLibrary_ThenRevealsN()
    {
        // Alice controls 2 permanents: a creature + an artifact.
        var bear = new Creature("Grizzly Bear", "{1}{G}", 2, 2);
        bear.SetOwner(_alice);
        bear.SetController(_alice);
        bear.SetZone(ZoneType.Battlefield);
        _alice.Zones.Battlefield.AddCard(bear);

        var mox = new Artifact("Mox", "{0}");
        mox.SetOwner(_alice);
        mox.SetController(_alice);
        mox.SetZone(ZoneType.Battlefield);
        _alice.Zones.Battlefield.AddCard(mox);

        // The library holds only permanent cards, so both cards revealed (as many as were shuffled in) come back.
        var libCreature = new Creature("Hill Giant", "{3}{R}", 3, 3);
        libCreature.SetOwner(_alice);
        var libArtifact = new Artifact("Sol Ring", "{1}");
        libArtifact.SetOwner(_alice);
        var libLand = new Land("Mountain", subtypes: new[] { CardSubtype.Mountain })
            { Owner = _alice };
        foreach (var c in new ICard[] { libCreature, libArtifact, libLand })
        {
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        var result = await GlimpseOfTomorrowFactory.ResolveAsync(_alice, Majik.Core.Abilities.ResolutionContext.For(_alice, null, null, chosenTargets: null));

        // Step 1 — both controller-side permanents got bulk-moved.
        result.ShuffledIn.Should().HaveCount(2);
        result.ShuffledIn.Should().Contain(new Permanent[] { bear, mox });

        // Step 2/3 — exactly 2 permanent cards re-entered.
        result.RevealedHits.Should().HaveCount(2);
        result.RevealedHits.Should().AllSatisfy(c =>
        {
            c.Zone.Should().Be(ZoneType.Battlefield);
            Majik.Core.Cards.CurrentCharacteristics.IsPermanentCard(c).Should().BeTrue();
        });

        // Battlefield count = 2 (the hits).
        _alice.Zones.Battlefield.GetCards().Count().Should().Be(2);
    }

    [Fact]
    public async Task Resolve_NoPermanents_NoOp()
    {
        // No battlefield, no library — clean exit.
        var result = await GlimpseOfTomorrowFactory.ResolveAsync(_alice, Majik.Core.Abilities.ResolutionContext.For(_alice, null, null, chosenTargets: null));
        result.ShuffledIn.Should().BeEmpty();
        result.RevealedHits.Should().BeEmpty();
        result.RevealedNonHits.Should().BeEmpty();
    }

    [Fact]
    public async Task Resolve_LibraryEmptyAfterShuffleIn_StopsCleanly()
    {
        // Alice controls 3 permanents but starts with empty library.
        // After bulk-move, library has exactly 3 cards (all the permanents).
        // The reveal-until-N=3 may peel them all.
        var p1 = new Creature("A", "{R}", 1, 1); p1.SetOwner(_alice); p1.SetController(_alice);
        var p2 = new Creature("B", "{R}", 1, 1); p2.SetOwner(_alice); p2.SetController(_alice);
        var p3 = new Land("Mountain", subtypes: new[] { CardSubtype.Mountain })
            { Owner = _alice, Controller = _alice };
        foreach (var c in new Permanent[] { p1, p2, p3 })
        {
            c.SetZone(ZoneType.Battlefield);
            _alice.Zones.Battlefield.AddCard(c);
        }

        var result = await GlimpseOfTomorrowFactory.ResolveAsync(_alice, Majik.Core.Abilities.ResolutionContext.For(_alice, null, null, chosenTargets: null));

        // 3 in, 3 revealed, and a land card is a permanent card (Rule 110.4a): all three come back.
        result.ShuffledIn.Should().HaveCount(3);
        result.RevealedHits.Should().HaveCount(3);
        result.RevealedNonHits.Should().BeEmpty();
    }
}
