using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="KrenkoBaronOfTinStreetFactory"/>.
///
/// Krenko, Baron of Tin Street — {2}{R} Legendary Creature — Goblin, 3/3
/// (verified against Scryfall):
///   "Haste
///    {T}, Sacrifice an artifact: Put a +1/+1 counter on each Goblin you
///    control.
///    Whenever an artifact is put into a graveyard from the battlefield, you
///    may pay {R}. If you do, create a 1/1 red Goblin creature token. It gains
///    haste until end of turn."
///
/// Covers:
/// - Identity: {2}{R} 3/3 red Legendary Goblin with Haste, mana value 3.
/// - Activated ability: {T}, Sacrifice an artifact → +1/+1 counter on EACH
///   Goblin you control (including Krenko itself).
/// - Triggered ability: an artifact dying triggers a may-pay-{R} → create a
///   1/1 red Goblin token with haste (paid path mints the token; no-mana
///   path fizzles).
/// </summary>
[Trait("Color", "R")]
public class KrenkoBaronOfTinStreetFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Krenko_Identity()
    {
        var krenko = KrenkoBaronOfTinStreetFactory.Create(_alice);

        krenko.Should().BeOfType<Creature>();
        krenko.Name.Should().Be("Krenko, Baron of Tin Street");
        krenko.ManaCost.Should().Be("{2}{R}");
        krenko.ManaCostValue.TotalValue.Should().Be(3, "{2}{R} is mana value 3");
        krenko.HasType(CardType.Creature).Should().BeTrue();
        krenko.HasSupertype(CardSupertype.Legendary).Should().BeTrue("Krenko is legendary");
        krenko.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        krenko.BasePower.Should().Be(3);
        krenko.BaseToughness.Should().Be(3);
        krenko.HasEffectiveKeyword("Haste").Should().BeTrue("Krenko has Haste");
        CardColors.GetColors(krenko).Should().Contain(ManaColor.Red, "{R} in the cost makes Krenko red");
        krenko.Owner.Should().BeSameAs(_alice);
        krenko.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Krenko_HasActivatedAndTriggeredAbility()
    {
        var krenko = KrenkoBaronOfTinStreetFactory.Create(_alice);

        krenko.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1,
            "the {T}, Sacrifice an artifact counter ability");
        krenko.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "the artifact-into-graveyard token trigger");
    }

    // -----------------------------------------------------------------------
    // {T}, Sacrifice an artifact: +1/+1 counter on each Goblin you control.
    // -----------------------------------------------------------------------

    [Fact]
    public void TapSacArtifact_PutsCounterOnEachGoblinIncludingKrenko()
    {
        var krenko = KrenkoBaronOfTinStreetFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(krenko);
        krenko.SetZone(ZoneType.Battlefield);

        // Another Goblin you control.
        var otherGoblin = new Creature("Goblin Friend", "{R}", 1, 1,
            subtypes: new[] { CardSubtype.Goblin });
        otherGoblin.SetOwner(_alice);
        otherGoblin.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(otherGoblin);
        otherGoblin.SetZone(ZoneType.Battlefield);

        // A non-Goblin creature — must NOT get a counter.
        var elf = new Creature("Elf", "{G}", 1, 1, subtypes: new[] { CardSubtype.Elf });
        elf.SetOwner(_alice);
        elf.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(elf);
        elf.SetZone(ZoneType.Battlefield);

        var ability = krenko.Abilities.OfType<ActivatedAbility>().Single();
        foreach (var eff in ability.Effects) eff.Execute();

        krenko.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "Krenko is a Goblin you control — no 'other' qualifier");
        otherGoblin.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        elf.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0,
            "non-Goblins get no counter");
    }

    [Fact]
    public void TapSacArtifact_CostIsTapPlusSacrificeArtifact()
    {
        var krenko = KrenkoBaronOfTinStreetFactory.Create(_alice);
        var ability = krenko.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<SacrificeFilteredCost>().Should().HaveCount(1,
            "the cost includes sacrificing an artifact");
        // Tap cost is present (AdditionalCost.Tap) — at least two cost
        // components total.
        ability.Costs.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    // -----------------------------------------------------------------------
    // Artifact-into-graveyard trigger: may pay {R} → 1/1 red Goblin w/ haste.
    // -----------------------------------------------------------------------

    /// <summary>Krenko as a deck builds it, and an artifact, on the battlefield.</summary>
    private static (TestGame Game, Card Krenko) GameWithKrenko()
    {
        var game = new TestGame();
        var krenko = game.Place(game.Alice, KrenkoBaronOfTinStreetFactory.CardName);
        return (game, krenko);
    }

    private static async Task Die<T>(TestGame game, T permanent) where T : Permanent
    {
        permanent.SetOwner(game.Alice);
        permanent.SetController(game.Alice);
        game.Place(game.Alice, permanent);
        game.Leave(permanent, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static List<Creature> GoblinTokens(TestGame game) =>
        game.Alice.Zones.Battlefield.GetCards()
            .OfType<Creature>()
            .Where(c => c.IsToken && c.HasSubtype(CardSubtype.Goblin))
            .ToList();

    [Fact]
    public async Task ArtifactDies_PayingRed_CreatesHastyGoblinToken()
    {
        var (game, _) = GameWithKrenko();
        using var scope = game;
        // {R} in the pool, and yes to "you may pay".
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, new Artifact("Trinket", "{1}"));

        var tokens = GoblinTokens(game);
        tokens.Should().HaveCount(1, "paying {R} creates one 1/1 red Goblin token");
        var token = tokens.Single();
        token.BasePower.Should().Be(1);
        token.BaseToughness.Should().Be(1);
        token.HasEffectiveKeyword("Haste").Should().BeTrue("the token gains haste until end of turn");
        CardColors.GetColors(token).Should().Contain(ManaColor.Red, "1/1 red Goblin token");
        game.Alice.ManaPool.Total.Should().Be(0, "{R} was paid");
    }

    [Fact]
    public async Task ArtifactDies_WithoutManaToPay_NoTokenCreated()
    {
        var (game, _) = GameWithKrenko();
        using var scope = game;
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, new Artifact("Trinket", "{1}"));

        GoblinTokens(game).Should().BeEmpty("no {R} available => no token");
    }

    [Fact]
    public async Task NonArtifactDies_DoesNotTrigger()
    {
        var (game, _) = GameWithKrenko();
        using var scope = game;
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, new Creature("Bear", "{1}{G}", 2, 2));

        GoblinTokens(game).Should().BeEmpty("a non-artifact death does not trigger the token maker");
        game.Alice.ManaPool.Total.Should().Be(1, "nothing asked for {R}");
    }
}
