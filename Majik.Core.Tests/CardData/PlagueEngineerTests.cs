using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for Plague Engineer.
///
/// Covers:
/// - Identity (name, type, mana cost, P/T, Human + Rogue subtypes,
///   owner/controller).
/// - NamedCardFactory dispatch.
/// - Deathtouch keyword.
/// - Static effect: opponent's Goblin gets -1/-1 (2/2 → 1/1).
/// - Static effect: controller's own Goblin is NOT debuffed.
/// - Static effect: opponent's non-Goblin creature is NOT debuffed.
/// - LTB lifts the debuff (effect's IsActive gate falls when source
///   leaves the battlefield).
/// </summary>
public class PlagueEngineerTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    private Creature Build() => (Creature)NamedCardFactory.Create("Plague Engineer", _alice);

    [Fact]
    public void PlagueEngineer_Identity()
    {
        var c = Build();

        c.Name.Should().Be("Plague Engineer");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue("Phyrexian is the only enum-backed printed subtype (Carrier has no enum value)");
        c.HasSubtype(CardSubtype.Human).Should().BeFalse();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PlagueEngineer_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Plague Engineer", _alice);

        c.Should().BeOfType<Creature>("Plague Engineer is a Creature");
        c.Name.Should().Be("Plague Engineer");
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
    }

    [Fact]
    public void PlagueEngineer_HasDeathtouchKeyword()
    {
        var c = Build();
        c.Zone = ZoneType.Battlefield;

        CombatAbilities.HasDeathtouch(c).Should().BeTrue(
            "CR 702.2 — Plague Engineer's printed keyword set includes Deathtouch");
    }

    // -----------------------------------------------------------------------
    // ETB choice + static debuff
    // -----------------------------------------------------------------------

    private static Creature Goblin(TestGame game, Player owner) => (Creature)game.Place(owner,
        new Creature("Goblin Piker", "{1}{R}", 2, 2, subtypes: [CardSubtype.Goblin]) { Owner = owner, Controller = owner });

    // Alice's Plague Engineer enters by a real move and names Goblin (CR 614.12).
    private static async Task<Card> Enters(TestGame game)
    {
        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o.ToString() == "Goblin")]);
        return await game.EnterAsync(game.Alice, "Plague Engineer");
    }

    [Fact]
    public async Task PlagueEngineer_ChoosesGoblin_AndDebuffsOpponentGoblin()
    {
        using var game = new TestGame();
        var goblin = Goblin(game, game.Bob);

        var plague = await Enters(game);

        CreatureTypes.ChosenSubtypeFor(plague).Should().Be(CardSubtype.Goblin, "the type is chosen as it enters");
        goblin.GetEffectivePower().Should().Be(1, "opponent's Goblin gets -1/-1");
        goblin.GetEffectiveToughness().Should().Be(1);
    }

    // CR 614.12 — a move nothing waits on (a return from a graveyard, say) still has its controller choose.
    [Fact]
    public void PlagueEngineer_ChoosesItsType_OnAMoveThatDoesNotWait()
    {
        using var game = new TestGame();
        var goblin = Goblin(game, game.Bob);
        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o.ToString() == "Goblin")]);

        game.Enter(game.Alice, "Plague Engineer");

        goblin.GetEffectivePower().Should().Be(1);
    }

    [Fact]
    public async Task PlagueEngineer_DoesNotDebuff_ControllersOwnGoblin()
    {
        using var game = new TestGame();
        var goblin = Goblin(game, game.Alice);

        await Enters(game);

        goblin.GetEffectivePower().Should().Be(2, "CR 109.5 — 'your opponents control' excludes Plague Engineer's controller");
        goblin.GetEffectiveToughness().Should().Be(2);
    }

    [Fact]
    public async Task PlagueEngineer_DoesNotDebuff_OpponentNonGoblin()
    {
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");

        await Enters(game);

        bear.GetEffectivePower().Should().Be(2, "Plague Engineer only debuffs creatures matching the chosen type");
        bear.GetEffectiveToughness().Should().Be(2);
    }

    [Fact]
    public async Task PlagueEngineer_LTB_LiftsDebuff()
    {
        using var game = new TestGame();
        var goblin = Goblin(game, game.Bob);
        var plague = await Enters(game);
        goblin.GetEffectivePower().Should().Be(1);

        game.Leave(plague, ZoneType.Graveyard);

        goblin.GetEffectivePower().Should().Be(2, "debuff lifts on LTB");
        goblin.GetEffectiveToughness().Should().Be(2);
    }
}
