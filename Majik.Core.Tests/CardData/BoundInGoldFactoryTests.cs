using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Bound in Gold ({2}{W} Enchantment — Aura), placed in a real game: it registers its restrictions as it
/// enters. The cast-from-hand games are in <c>BoundInGoldInAGameTests</c> (Majik.Core.Api.Tests).
/// </summary>
public class BoundInGoldFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    [Fact]
    public void BoundInGold_IsEnchantmentAura_WithTwoWhitePlusGeneric()
    {
        var bg = (Enchantment)_game.Game.CreateCard(_alice, "Bound in Gold");

        bg.Name.Should().Be("Bound in Gold");
        bg.HasType(CardType.Enchantment).Should().BeTrue();
        bg.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        bg.IsAura.Should().BeTrue();
        bg.ManaCost.Should().Be("{2}{W}");
        bg.Owner.Should().BeSameAs(_alice);
        bg.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Attached_RestrictsTheEnchantedCreature_UntilTheAuraLeaves()
    {
        var bear = (Permanent)_game.Place(_bob, "Grizzly Bears");
        var aura = (Permanent)_game.Enter(_alice, "Bound in Gold");
        aura.AttachTo(bear);

        AssertRestricted(bear, expected: true);

        _game.Leave(aura, ZoneType.Graveyard);

        AssertRestricted(bear, expected: false);
    }

    [Fact]
    public void TheRestriction_FollowsWhatTheAuraIsAttachedToNow()
    {
        var first = (Permanent)_game.Place(_bob, "Grizzly Bears");
        var second = (Permanent)_game.Place(_bob, "Runeclaw Bear");
        var aura = (Permanent)_game.Enter(_alice, "Bound in Gold");
        aura.AttachTo(first);

        AssertRestricted(first, expected: true);
        AssertRestricted(second, expected: false);

        aura.AttachTo(second);

        AssertRestricted(first, expected: false);
        AssertRestricted(second, expected: true);
    }

    private void AssertRestricted(Permanent creature, bool expected)
    {
        _game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotAttack).Should().Be(expected);
        _game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock).Should().Be(expected);
    }
}
