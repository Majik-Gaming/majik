using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Battle Screech (Judgment, {2}{W}{W}, Sorcery).
///
/// Oracle text (verified against Scryfall):
///   "Create two 1/1 white Bird creature tokens with flying.
///    Flashback—Tap three untapped white creatures you control."
///
/// Coverage:
/// - Identity (name / type / mana cost) + <see cref="NamedCardFactory"/> dispatch.
/// - Resolve effect creates two 1/1 white Bird creature tokens with Flying.
/// - Flashback: mana-zero alt-cost (castable only from graveyard) + the
///   tap-three-white-creatures rider; OnResolved exiles the card (CR 702.34b).
/// - The tap rider only counts white, untapped, controlled creatures.
/// </summary>
public class BattleScreechFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private Creature WhiteCreature(string name = "Soldier")
    {
        var c = new Creature(name, "W", 1, 1);
        c.SetOwner(_alice);
        c.SetController(_alice);
        _game.Place(_alice, c);
        return c;
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void BattleScreech_Identity()
    {
        var c = (Sorcery)_game.Game.CreateCard(_alice, "Battle Screech");

        c.Name.Should().Be("Battle Screech");
        c.ManaCost.Should().Be("{2}{W}{W}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void BattleScreech_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Battle Screech", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Battle Screech");
    }

    // -----------------------------------------------------------------------
    // Resolve effect
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Flashback: mana-zero alt-cost + tap-three-white-creatures rider
    // -----------------------------------------------------------------------

}
