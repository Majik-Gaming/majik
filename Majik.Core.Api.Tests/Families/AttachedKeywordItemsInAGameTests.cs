using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cases of the attached and group keyword lines that no family game arranges.</summary>
public sealed class AttachedKeywordItemsInAGameTests
{
    private const string Host = "Siege Mastodon";

    // CR 700.2, 608.2h: "artifact and/or enchantment" counts a permanent that is both of them once.
    [Theory]
    [InlineData("All That Glitters")]
    [InlineData("Nettlecyst")]
    public void AnArtifactEnchantment_IsCountedOnce(string name)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Alice, Host);
        var both = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Services.Effects.Register(TypeEffects.AddType(both, CardType.Enchantment));
        var worn = (Permanent)game.Place(game.Alice, name);
        using (game.Game.EnterScope()) worn.AttachTo(creature);
        game.CheckStateBasedActions();

        // The attached card and the artifact enchantment: two permanents.
        creature.GetEffectivePower().Should().Be(3 + 2);
        creature.GetEffectiveToughness().Should().Be(5 + 2);
    }

    // CR 702.83a, 613.1f: a creature that was given exalted has the keyword, not only its trigger.
    [Fact]
    public void SublimeArchangel_GivesTheKeywordToItsControllersOtherCreatures()
    {
        using var game = new TestGame();
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var angel = (Permanent)game.Place(game.Alice, "Sublime Archangel");
        game.CheckStateBasedActions();

        mine.HasEffectiveKeyword("Exalted").Should().BeTrue();
        theirs.HasEffectiveKeyword("Exalted").Should().BeFalse();

        game.Services.Zones.MoveCard(angel, ZoneType.Battlefield, ZoneType.Graveyard, game.Alice);
        game.CheckStateBasedActions();
        mine.HasEffectiveKeyword("Exalted").Should().BeFalse("the Angel is gone (CR 611.3b)");
    }

    // CR 603.3, 702.21a: a ward that has triggered counters the spell though the Aura that gave it has left.
    [Fact]
    public async Task ShelteredByGhosts_LeavesWithItsWardOnTheStack_TheSpellIsStillCountered()
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Alice, Host);
        var aura = (Permanent)game.Place(game.Alice, "Sheltered by Ghosts", ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: Majik.Core.Services.AuraEntry.AttachedTo(creature));
        await game.ResolveAsync();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        game.Script(game.Bob).QueueTargets([creature]);

        (await game.CastAsync(game.Bob, bolt)).Should().BeTrue();
        game.Services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard, game.Alice);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        ((Creature)creature).Damage.Should().Be(0, "the spell was countered");
    }
}
