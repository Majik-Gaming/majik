using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Utopia Sprawl — Enchantment — Aura {G}.
///
///   "Enchant Forest
///    As this Aura enters, choose a color.
///    Whenever enchanted Forest is tapped for mana, its controller adds an
///    additional one mana of the chosen color."
///
/// Covers:
///   - Card identity (name, type, Aura subtype, mana cost, owner/controller).
///   - <see cref="NamedCardFactory"/> dispatch hands back the same shape.
///   - The mana-doubling trigger fires when the enchanted Forest is tapped,
///     adding one mana of the chosen color to the Forest's controller's pool.
///   - Tapping a DIFFERENT Forest (not the enchanted one) does not trigger.
///   - "Enchant Forest" cast-time predicate only accepts Forests.
/// </summary>
public class UtopiaSprawlTests
{
    private const string Sprawl = "Utopia Sprawl";

    private static Enchantment Build() => (Enchantment)NamedCardFactory.Create(Sprawl, new Player("Alice", 20));

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void UtopiaSprawl_Identity_EnchantmentAuraAtG()
    {
        var alice = new Player("Alice", 20);
        var sprawl = (Enchantment)NamedCardFactory.Create(Sprawl, alice);

        sprawl.Name.Should().Be("Utopia Sprawl");
        sprawl.HasType(CardType.Enchantment).Should().BeTrue();
        sprawl.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        sprawl.IsAura.Should().BeTrue();
        sprawl.ManaCost.Should().Be("{G}");
        sprawl.Owner.Should().BeSameAs(alice);
        sprawl.Controller.Should().BeSameAs(alice);
    }

    [Fact]
    public void UtopiaSprawl_SingleArgDispatch_AttachesManaTrigger()
    {
        Build().Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);
    }

    // -----------------------------------------------------------------------
    // Mana-doubling trigger
    // -----------------------------------------------------------------------

    // Alice casts the Aura on the Forest and names a colour as it enters (CR 303.4, 614.12).
    private static async Task<Permanent> CastOn(TestGame game, Permanent forest, ManaColor color)
    {
        game.SetTurn(game.Alice);
        var sprawl = game.Place(game.Alice, Sprawl, ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueChoice(_ => [color]);
        (await game.CastAsync(game.Alice, sprawl, forest)).Should().BeTrue();
        await game.ResolveAsync();
        var permanent = (Permanent)sprawl;
        permanent.AttachedTo.Should().BeSameAs(forest);
        return permanent;
    }

    private static async Task Tap(TestGame game, Player player, Permanent land)
    {
        var ability = land.Abilities.OfType<ManaAbility>().Single();
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    /// <summary>
    /// Enchant a Forest, choose blue. Tapping it for {G} puts {G} in the pool and the trigger adds the chosen {U}
    /// at once, without the stack (CR 605.4a).
    /// </summary>
    [Fact]
    public async Task EnchantedForestTappedForMana_AddsChosenColor()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        await CastOn(game, forest, ManaColor.Blue);

        await Tap(game, game.Alice, forest);

        game.Alice.ManaPool.Green.Should().Be(1, "the Forest's own {G}");
        game.Alice.ManaPool.Blue.Should().Be(1, "Utopia Sprawl adds the chosen color");
    }

    /// <summary>"Its controller adds": the Forest is Bob's, the Aura Alice's.</summary>
    [Fact]
    public async Task BonusManaGoesToForestController_NotAuraOwner()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        await CastOn(game, forest, ManaColor.Red);
        game.SetTurn(game.Bob);

        await Tap(game, game.Bob, forest);

        game.Bob.ManaPool.Green.Should().Be(1);
        game.Bob.ManaPool.Red.Should().Be(1, "the Forest's controller gets the bonus");
        game.Alice.ManaPool.Red.Should().Be(0, "the Aura's controller does not");
    }

    [Fact]
    public async Task UnenchantedForestTapped_DoesNotTrigger()
    {
        using var game = new TestGame();
        var enchanted = (Permanent)game.Place(game.Alice, "Forest");
        var other = (Permanent)game.Place(game.Alice, "Forest");
        await CastOn(game, enchanted, ManaColor.Blue);

        await Tap(game, game.Alice, other);

        game.Alice.ManaPool.Green.Should().Be(1);
        game.Alice.ManaPool.Blue.Should().Be(0, "only the enchanted Forest matters");
    }

    // -----------------------------------------------------------------------
    // Enchant Forest — cast-time target predicate
    // -----------------------------------------------------------------------

    [Fact]
    public async Task CastingIt_OnlyOffersForests()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Mountain");

        await CastOn(game, forest, ManaColor.Blue);

        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().ContainSingle("only Forests are legal targets")
            .Which.Should().BeSameAs(forest);
    }
}
