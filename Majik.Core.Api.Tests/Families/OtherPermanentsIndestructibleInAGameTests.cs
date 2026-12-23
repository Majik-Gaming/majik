using FluentAssertions;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Other permanents you control have indestructible." (Avacyn, Angel of Hope; CR 611.3a, 613.1f, 702.12b):
/// which permanents have it, and what still removes them.</summary>
public sealed class OtherPermanentsIndestructibleInAGameTests
{
    private const string Avacyn = "Avacyn, Angel of Hope";

    private static TestGame Table(int seats) =>
        new(carol: seats > 2 ? new TestSeat() : null, dave: seats > 3 ? new TestSeat() : null);

    private static async Task Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.SetTurn(player);
        game.AddMana(player, mana);
        (await game.CastAsync(player, spell, targets)).Should().BeTrue(name);
        await game.ResolveAsync();
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryPermanentTypeTokensAndLaterArrivalsSurviveDestruction_AndNobodyElses(int seats)
    {
        using var game = Table(seats);
        var avacyn = Put(game, game.Alice, Avacyn);
        var yours = new List<Permanent> { avacyn };
        foreach (var name in new[] { "Island", "Mind Stone", "Glorious Anthem", "Grizzly Bears", "Jace Beleren" })
            yours.Add(Put(game, game.Alice, name));
        await Cast(game, game.Alice, "Raise the Alarm", "1W");
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();
        tokens.Should().HaveCount(2);
        yours.AddRange(tokens);
        var theirs = game.Players.Where(p => p != game.Alice)
            .SelectMany(p => new[] { Put(game, p, "Grizzly Bears"), Put(game, p, "Mind Stone") }).ToList();
        var theirLands = game.Players.Where(p => p != game.Alice).Select(p => Put(game, p, "Forest")).ToList();

        await Cast(game, game.Bob, "Planar Cleansing", "3WWW");
        await Cast(game, game.Bob, "Armageddon", "3W");

        yours.Should().OnlyContain(p => p.Zone == ZoneType.Battlefield, "each has indestructible (CR 702.12b)");
        theirs.Concat(theirLands).Should().OnlyContain(p => p.Zone == ZoneType.Graveyard, "another player's have not");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APermanentThatChangesControllerHasItOnlyUnderAvacynsController(int seats)
    {
        using var game = Table(seats);
        Put(game, game.Alice, Avacyn);
        var stolen = Put(game, game.Alice, "Grizzly Bears");
        var taken = Put(game, game.Bob, "Hill Giant");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(taken, game.Alice));

        await Cast(game, game.Bob, "Damnation", "2BB");

        stolen.Zone.Should().Be(ZoneType.Graveyard, "its controller does not control Avacyn (CR 109.5, 611.3a)");
        taken.Zone.Should().Be(ZoneType.Battlefield, "Avacyn's controller controls it now");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AvacynUnderAnotherPlayerProtectsThatPlayersPermanents(int seats)
    {
        using var game = Table(seats);
        var avacyn = Put(game, game.Alice, Avacyn);
        var alices = Put(game, game.Alice, "Grizzly Bears");
        var taker = game.Players[^1];
        var takers = Put(game, taker, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(avacyn, taker));

        await Cast(game, game.Alice, "Damnation", "2BB");

        (avacyn.Zone, alices.Zone, takers.Zone)
            .Should().Be((ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Battlefield), "\"you\" is Avacyn's controller (CR 109.5)");
    }

    [Fact]
    public async Task ZeroToughnessAndSacrificeAreNotDestruction()
    {
        using var game = Table(2);
        var avacyn = Put(game, game.Alice, Avacyn);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Script(game.Bob).QueueX(2);
        await Cast(game, game.Bob, "Toxic Deluge", "2B");
        bears.Zone.Should().Be(ZoneType.Graveyard, "0 toughness (CR 704.5f)");
        avacyn.Zone.Should().Be(ZoneType.Battlefield);

        using var second = Table(2);
        var giant = Put(second, second.Alice, "Hill Giant");
        second.Services.Effects.Register(ControlEffects.Gain(Put(second, second.Bob, Avacyn), second.Alice));
        second.Script(second.Alice).QueueFromBattlefield(giant);
        await Cast(second, second.Bob, "Diabolic Edict", "1B", second.Alice);
        giant.Zone.Should().Be(ZoneType.Graveyard, "a sacrifice is not destruction (CR 701.21a)");
    }

    // CR 120.6, 704.5g — the damage stays marked while indestructible, and kills once it is gone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MarkedLethalDamageKillsOnceAvacynLeavesOrLosesItsAbilities(bool leaves)
    {
        using var game = Table(2);
        var avacyn = Put(game, game.Alice, Avacyn);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        await Cast(game, game.Bob, "Lightning Bolt", "R", bears);
        (bears.Zone, bears.MarkedDamage).Should().Be((ZoneType.Battlefield, 3));

        if (leaves) await Cast(game, game.Bob, "Swords to Plowshares", "W", avacyn);
        else game.Services.Effects.Register(AbilityEffects.LoseAll(avacyn));
        game.CheckStateBasedActions();

        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2, 700.4 — one effect destroys everything at once, so what Avacyn protected as it began survives with it gone.
    [Fact]
    public async Task ASweepThatDestroysAvacynLeavesWhatItProtected()
    {
        using var game = Table(2);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var avacyn = Put(game, game.Alice, Avacyn);
        var late = Put(game, game.Alice, "Hill Giant");
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(avacyn, "indestructible"));
        CombatAbilities.HasIndestructible(avacyn).Should().BeFalse();

        await Cast(game, game.Bob, "Damnation", "2BB");

        (bears.Zone, avacyn.Zone, late.Zone)
            .Should().Be((ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Battlefield));
    }
}
