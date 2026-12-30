using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// "{X}: Destroy each nonland permanent with mana value X whose controller was dealt combat damage by this creature this
/// turn. Activate only once each turn." in a real game (CR 120.3, 510.2, 602.5b).
/// </summary>
public sealed class SteelHellkiteInAGameTests
{
    private readonly TestGame _game = new(
        alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // Combat damage through the one place damage is dealt (CR 120), which records it.
    private void Hit(object target, Permanent source, int amount)
    {
        using var scope = _game.Game.EnterScope();
        DamageFunnel.Deal(target, amount, source, combat: true);
    }

    private Permanent Hellkite() => (Permanent)_game.Place(_alice, "Steel Hellkite");

    private Creature MakePermanent(Player owner, string name, string cost, int p = 1, int t = 1) =>
        _game.Place(owner, new Creature(name, cost, p, t));

    private static ActivatedAbility Sweep(ICard bearer) =>
        bearer.Abilities.OfType<ActivatedAbility>().Single(a => VariableXCostExpansion.HasVariableX(a.Costs));

    private async Task ResolveSweep(ActivatedAbility sweep, int x)
    {
        _game.Script(_alice).QueueX(x);
        if (x > 0) _game.AddMana(_alice, x.ToString(System.Globalization.CultureInfo.InvariantCulture));
        (await _game.ActivateAsync(_alice, sweep)).Should().BeTrue();
        await _game.ResolveAsync();
    }

    [Fact]
    public async Task DestructionSweep_DestroysPermanentsWithMatchingMv()
    {
        var hellkite = Hellkite();
        var bobBear = MakePermanent(_bob, "Grizzly Bears", "{1}{G}", 2, 2);
        var bobOgre = MakePermanent(_bob, "Hill Giant", "{3}{R}", 3, 3);
        var aliceBear = MakePermanent(_alice, "Friendly Bear", "{1}{G}", 2, 2);

        Hit(_bob, hellkite, 3);

        await ResolveSweep(Sweep(hellkite), 2);

        _bob.Zones.Graveyard.GetCards().Should().Contain(bobBear);
        _bob.Zones.Battlefield.GetCards().Should().Contain(bobOgre);
        _alice.Zones.Battlefield.GetCards().Should().Contain(aliceBear,
            "Alice took no combat damage from Steel Hellkite");
    }

    // A bot answers the waiting sweep only for a permanent of a player the Hellkite hit, with that mana value.
    [Theory]
    [InlineData(true, 2, true)]
    [InlineData(true, 3, false)]
    [InlineData(false, 2, false)]
    public async Task DestructionSweep_OnTheStack_IsReadByABot(bool wasHit, int x, bool expected)
    {
        var hellkite = Hellkite();
        var skeletons = (Permanent)_game.Place(_bob, "Drudge Skeletons");
        if (wasHit) Hit(_bob, hellkite, 3);
        _game.Script(_alice).QueueX(x);
        _game.AddMana(_alice, x.ToString(System.Globalization.CultureInfo.InvariantCulture));

        (await _game.ActivateAsync(_alice, Sweep(hellkite))).Should().BeTrue();

        (Majik.Core.Players.Agents.RegenerationWorth.For(_game.Context(_bob), skeletons) > 0).Should().Be(expected);
    }

    [Fact]
    public async Task DestructionSweep_DamageToACreature_DoesNotCountItsController()
    {
        var hellkite = Hellkite();
        var bobBlocker = MakePermanent(_bob, "Memnite", "{0}", 1, 1);
        var bobOne = MakePermanent(_bob, "Birds of Paradise", "{G}", 0, 1);

        Hit(bobBlocker, hellkite, 1);

        await ResolveSweep(Sweep(hellkite), 1);

        _bob.Zones.Battlefield.GetCards().Should().Contain(bobOne,
            "damage dealt to Bob's creature is not damage dealt to Bob");
    }

    [Fact]
    public async Task DestructionSweep_NoVictims_IsNoOp()
    {
        var hellkite = Hellkite();
        var bobBear = MakePermanent(_bob, "Grizzly Bears", "{1}{G}", 2, 2);

        await ResolveSweep(Sweep(hellkite), 2);

        _bob.Zones.Battlefield.GetCards().Should().Contain(bobBear);
    }

    [Fact]
    public async Task VictimSet_IsClearedOnTurnStart()
    {
        var hellkite = Hellkite();
        Hit(_bob, hellkite, 3);
        await _game.RunTurnAsync(_bob, 2);
        var bobBear = MakePermanent(_bob, "Grizzly Bears", "{1}{G}", 2, 2);

        await ResolveSweep(Sweep(hellkite), 2);

        _bob.Zones.Battlefield.GetCards().Should().Contain(bobBear);
    }

    [Fact]
    public async Task DestructionSweep_ExcludesLands_NotTokens()
    {
        var hellkite = Hellkite();
        var bobToken = MakePermanent(_bob, "Soldier", "{0}", 1, 1);
        bobToken.MarkAsToken();
        var bobLand = _game.Place(_bob, new Land("Wastes"));

        Hit(_bob, hellkite, 1);

        await ResolveSweep(Sweep(hellkite), 0);

        _bob.Zones.Battlefield.GetCards().Should().NotContain(bobToken);
        _bob.Zones.Battlefield.GetCards().Should().Contain(bobLand);
    }

    [Fact]
    public async Task DestructionSweep_LeavesAnIndestructiblePermanent()
    {
        var hellkite = Hellkite();
        var colossus = MakePermanent(_bob, "Colossus", "{2}", 2, 2);
        colossus.AddAbility(new KeywordAbility("Indestructible", colossus, _bob));
        Hit(_bob, hellkite, 5);

        await ResolveSweep(Sweep(hellkite), 2);

        _bob.Zones.Battlefield.GetCards().Should().Contain(colossus, "CR 702.12b");
    }

    [Fact]
    public async Task DestructionSweep_KeysVictimsBySource_NotForeignDamage()
    {
        var hellkite = Hellkite();
        var bobBear = MakePermanent(_bob, "Grizzly Bears", "{1}{G}", 2, 2);
        var otherAttacker = MakePermanent(_alice, "Random Beater", "{2}", 3, 3);
        Hit(_bob, otherAttacker, 3);

        await ResolveSweep(Sweep(hellkite), 2);

        _bob.Zones.Battlefield.GetCards().Should().Contain(bobBear,
            "only damage dealt by the sweep's source this turn counts");
    }

    [Fact]
    public async Task DestructionSweep_OnABearerThatGainedIt_AsksAboutTheBearersDamage()
    {
        // CR 201.5a, 613.1f: the gained ability's "this creature" is the creature that has it.
        var cauldron = (Permanent)_game.Place(_alice, "Agatha's Soul Cauldron");
        var bearer = MakePermanent(_alice, "Bearer", "{G}", 1, 1);
        var card = _game.Place(_alice, "Steel Hellkite", Majik.Core.Zones.ZoneType.Graveyard);
        (await _game.ActivateAsync(_alice, cauldron.Abilities.OfType<ActivatedAbility>().Single(), card, bearer)).Should()
            .BeTrue();
        await _game.ResolveAsync();
        var bobBear = MakePermanent(_bob, "Grizzly Bears", "{1}{G}", 2, 2);
        Hit(_bob, bearer, 2);

        await ResolveSweep(bearer.EffectiveAbilities.OfType<ActivatedAbility>()
            .Single(a => VariableXCostExpansion.HasVariableX(a.Costs)), 2);

        _bob.Zones.Graveyard.GetCards().Should().Contain(bobBear);
    }
}
