using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the printed rulings say about "sacrifices ... of their choice" (CR 101.4, 603.10a, 608.2h,
/// 701.21a), played on the cards that raise each question.</summary>
public sealed class PlayerSacrificesRulingsInAGameTests
{
    private const string Bear = "Grizzly Bears";

    [Fact]
    public async Task TwoDictatesGoBackAndForthUntilSomebodyHasNoCreature()
    {
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Bob);
        game.Place(you, "Dictate of Erebos");
        game.Place(foe, "Dictate of Erebos");
        var first = game.Place(you, Bear);
        for (var i = 0; i < 2; i++) game.Place(you, Bear);
        for (var i = 0; i < 3; i++) game.Place(foe, Bear);
        var given = game.Record<PermanentSacrificedEvent>();

        await Bolt(game, you, first);

        Assert.Equal(2, given.Count(sacrifice => sacrifice.SacrificingPlayer == you));
        Assert.Equal(3, given.Count(sacrifice => sacrifice.SacrificingPlayer == foe));
        Assert.Empty(Creatures(you));
        Assert.Empty(Creatures(foe));
    }

    // CR 603.10a: each of the creatures that died together is one trigger.
    [Fact]
    public async Task ButcherOfMalakirTriggersOnceForEachCreatureThatDiedTogether()
    {
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Bob);
        game.Place(you, "Butcher of Malakir");
        for (var i = 0; i < 2; i++) game.Place(you, Bear);
        for (var i = 0; i < 3; i++) game.Place(foe, "Hill Giant");
        var clasm = game.Place(you, "Pyroclasm", ZoneType.Hand);
        game.AddMana(you, "1R");

        Assert.True(await game.CastAsync(you, clasm));
        await game.ResolveAsync();

        Assert.Single(Creatures(foe));
    }

    [Fact]
    public async Task TectonicBreakForZeroTakesNoLand()
    {
        using var game = new TestGame();
        foreach (var seat in game.Players) game.Place(seat, "Forest");
        var spell = game.Place(game.Alice, "Tectonic Break", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueX(0);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.All(game.Players, seat =>
            Assert.Single(seat.Zones.Battlefield.CardsView, card => card.Name == "Forest"));
    }

    [Fact]
    public async Task ClipWingsLeavesAnOpponentWithoutAFlierUntouched()
    {
        using var game = new TestGame(carol: new());
        var grounded = game.Place(game.Bob, Bear);
        var flier = game.Place(game.Carol, "Storm Crow");
        var walker = game.Place(game.Carol, Bear);
        var mine = game.Place(game.Alice, "Storm Crow");
        var spell = game.Place(game.Alice, "Clip Wings", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flier.Zone);
        Assert.All(new[] { grounded, walker, mine }, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
    }

    // CR 608.2c: nothing to give up leaves the rest of the spell to happen.
    [Fact]
    public async Task GethsVerdictStillTakesTheLifeFromAPlayerWithNoCreature()
    {
        using var game = new TestGame();
        var land = game.Place(game.Bob, "Forest");
        var spell = game.Place(game.Alice, "Geth's Verdict", ZoneType.Hand);
        game.AddMana(game.Alice, "BB");

        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    // CR 702.11c, 702.12b: a hexproof player is not a target, and indestructible does not stop a sacrifice.
    [Fact]
    public async Task AHexproofPlayerIsNotTargetedButIsOneOfEachPlayer()
    {
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Bob);
        game.Place(foe, "Leyline of Sanctity");
        var sturdy = game.Place(foe, "Darksteel Myr");
        var edict = game.Place(you, "Cruel Edict", ZoneType.Hand);
        game.AddMana(you, "1B");

        Assert.False(await game.CastAsync(you, edict));
        Assert.Equal(ZoneType.Hand, edict.Zone);

        var blood = game.Place(you, "Innocent Blood", ZoneType.Hand);
        game.AddMana(you, "B");
        Assert.True(await game.CastAsync(you, blood));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, sturdy.Zone);
    }

    // CR 608.2h: "its controller" is whoever controls the creature that entered, and that creature may be the one.
    [Fact]
    public async Task TaintedAetherMayTakeTheCreatureThatEntered()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Tainted Aether");
        game.SetTurn(game.Bob);
        var bear = game.Place(game.Bob, Bear, ZoneType.Hand);
        game.AddMana(game.Bob, "1G");

        Assert.True(await game.CastAsync(game.Bob, bear));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    // CR 704.3: the blocker that took lethal damage is gone before the ability is put on the stack.
    [Fact]
    public async Task PhyrexianObliteratorsCountIsChosenAfterTheLethallyDamagedCreatureHasDied()
    {
        using var game = new TestGame();
        var obliterator = (Permanent)game.Place(game.Alice, "Phyrexian Obliterator");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Forest");
        var given = game.Record<PermanentSacrificedEvent>();

        using (game.Game.EnterScope())
        {
            DamageFunnel.Deal(obliterator, 3, giant, combat: true);
            DamageFunnel.Deal(giant, 5, obliterator, combat: true);
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, giant.Zone);
        Assert.Equal(3, given.Count);
        Assert.DoesNotContain(given, sacrifice => sacrifice.SacrificedCard == giant);
        Assert.Single(game.Bob.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CelestialFlareTakesOnlyAnAttackingOrBlockingCreature(bool blocking)
    {
        using var game = new TestGame();
        var (you, foe) = (game.Alice, game.Bob);
        var (attacking, defending) = blocking ? (you, foe) : (foe, you);
        var attacker = (Permanent)game.Place(attacking, Bear);
        var bystander = game.Place(foe, "Hill Giant");
        var fighter = blocking ? (Permanent)game.Place(foe, "Wall of Stone") : attacker;
        game.SetTurn(attacking, StepStateType.DeclareBlockers);
        LiveAttack.Declare(attacking, defending, attacker);
        if (blocking) LiveAttack.Block(fighter, attacker);
        var spell = game.Place(you, "Celestial Flare", ZoneType.Hand);
        game.AddMana(you, "WW");

        Assert.True(await game.CastAsync(you, spell, foe));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, fighter.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
        // CR 509.1h: what it blocked stays blocked.
        if (blocking) Assert.True(attacker.IsBlocked());
    }

    private static IEnumerable<Card> Creatures(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Creature>();

    private static async Task Bolt(TestGame game, Player caster, Card creature)
    {
        var bolt = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, bolt, creature));
        await game.ResolveAsync();
    }
}
