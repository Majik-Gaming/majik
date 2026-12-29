using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Build and play the printed reanimation Aura.
///
/// Covers:
/// - Card identity (Enchantment + Aura subtype, mana cost, owner/controller).
/// - NamedCardFactory dispatch.
/// - SpellDefinition target shape: creature CARDs in graveyards.
/// - Resolve effect reanimates the chosen creature + auto-attaches the aura.
/// - LTB trigger sacrifices the attached creature on leave-battlefield.
/// </summary>
public class AnimateDeadDefinitionTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    [Fact]
    public void AnimateDead_Identity()
    {
        var c = _game.Game.CreateCard(_alice, "Animate Dead");

        c.Name.Should().Be("Animate Dead");
        var enchantment = c.Should().BeOfType<Enchantment>().Subject;
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        enchantment.IsAura.Should().BeTrue();
        c.ManaCost.Should().Be("{1}{B}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void AnimateDead_DispatchesViaNamedCardFactory()
    {
        var c = _game.Game.CreateCard(_alice, "Animate Dead");

        c.Should().BeOfType<Enchantment>("Animate Dead is an Enchantment");
        c.Name.Should().Be("Animate Dead");
        c.ManaCost.Should().Be("{1}{B}");
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
    }

    [Fact]
    public void AnimateDead_BuildSpellDefinition_ListsCreatureCardsInGraveyardsAsTargets()
    {
        var alice = _game.Alice;
        var bob = _game.Bob;

        // Mix of cards in graveyards — only creature cards should be
        // returned as candidates.
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        _game.Place(alice, bear, ZoneType.Graveyard);

        var bolt = new Instant("Lightning Bolt", "{R}");
        _game.Place(alice, bolt, ZoneType.Graveyard);

        var giant = new Creature("Hill Giant", "{3}{R}", 3, 3);
        _game.Place(bob, giant, ZoneType.Graveyard);

        var aura = _game.Place(alice, "Animate Dead", ZoneType.Hand);
        var resolve = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, _game.Services)!;
        var def = resolve(aura, alice, _game.Services.Stack)!;

        def.TargetRequests.Should().HaveCount(1);
        var request = def.TargetRequests[0];
        request.MinTargets.Should().Be(1);
        request.MaxTargets.Should().Be(1);
        request.CandidatesIn(_game.Context(_game.Alice)).Should().Contain(new object[] { bear, giant },
            "creature cards in any graveyard are legal targets (CR 700.6)");
        request.CandidatesIn(_game.Context(_game.Alice)).Should().NotContain(bolt,
            "Lightning Bolt is an instant — not a creature card");
    }

    [Fact]
    public async Task AnimateDead_EntersEnchantingTheGraveyardCard_ThenReanimatesIt()
    {
        var giant = _game.Place(_game.Bob, "Hill Giant", ZoneType.Graveyard);
        var aura = (Permanent)_game.Place(_game.Alice, "Animate Dead", ZoneType.Hand);
        object? enchantedAtEntry = null;
        _game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == aura && move.ToZone == ZoneType.Battlefield) enchantedAtEntry = aura.Enchanted;
        });
        _game.Services.Zones.MoveCardTo(aura, ZoneType.Battlefield);
        enchantedAtEntry.Should().BeSameAs(giant);
        await _game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Battlefield);
        giant.Controller.Should().BeSameAs(_game.Alice);
        aura.Enchanted.Should().BeSameAs(giant);
        aura.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnimateDead_LTB_SacrificesTheCreatureItReturned()
    {
        var host = _game.Place(_game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var aura = _game.Enter(_game.Alice, "Animate Dead");
        await _game.ResolveAsync();
        aura.Zone.Should().Be(ZoneType.Battlefield);
        host.Zone.Should().Be(ZoneType.Battlefield);
        _game.Services.Zones.MoveCardTo(aura, ZoneType.Exile);
        await _game.ResolveAsync();
        host.Zone.Should().Be(ZoneType.Graveyard);
    }
}
