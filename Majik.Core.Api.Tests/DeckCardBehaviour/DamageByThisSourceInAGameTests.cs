using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5774 — Steel Hellkite's "a player dealt combat damage by this creature this
/// turn", read from the turn's history of damage: the
/// source is an object (CR 400.7), the recipient whoever was actually dealt the
/// damage (CR 120.3, 615). Three seats throughout.
/// </summary>
public sealed class DamageByThisSourceInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: ["Island", "Island", "Island", "Island", "Island"]),
        bob: new(Deck: ["Island", "Island", "Island", "Island"]),
        carol: new(Deck: ["Island", "Island", "Island", "Island"]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol!;

    public void Dispose() => _game.Dispose();

    private Permanent Put(Player player, string name) => (Permanent)_game.Place(player, name);

    private static ActivatedAbility Sweep(Permanent hellkite) =>
        hellkite.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn);

    private async Task Attack(int turn, params (Permanent Attacker, object Defender)[] attacks)
    {
        _game.Script(Alice).QueueAttackers(new CombatPlan(
            attacks.Select(a => new AttackerDeclaration(a.Attacker, a.Defender)).ToArray()));
        await _game.RunTurnAsync(Alice, turn);
    }

    private async Task ActivateSweep(Permanent hellkite, int x)
    {
        _game.AddMana(Alice, x.ToString());
        _game.Script(Alice).QueueX(x);
        (await _game.ActivateAsync(Alice, Sweep(hellkite))).Should().BeTrue();
    }

    private async Task SweepFor(Permanent hellkite, int x)
    {
        await ActivateSweep(hellkite, x);
        await _game.ResolveAsync();
    }

    private async Task Cast(Player caster, string name, string mana, params object[] targets)
    {
        var card = _game.Place(caster, name, ZoneType.Hand);
        _game.AddMana(caster, mana);
        (await _game.CastAsync(caster, card, targets)).Should().BeTrue(name);
        await _game.ResolveAsync();
    }

    // ── Steel Hellkite ──────────────────────────────────────────────────

    [Fact]
    [Validates("Steel Hellkite", 3)]
    public async Task Hellkite_DestroysOnlyTheNonlandPermanentsOfThePlayerItDealtCombatDamage()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        var bobOne = Put(Bob, "Llanowar Elves");
        var bobLand = Put(Bob, "Forest");
        var carolTwo = Put(Carol, "Grizzly Bears");
        var aliceTwo = Put(Alice, "Grizzly Bears");

        await Attack(1, (hellkite, Bob));
        await SweepFor(hellkite, 2);

        Bob.LifeTotal.Should().Be(15);
        bobTwo.Zone.Should().Be(ZoneType.Graveyard);
        new[] { bobOne.Zone, bobLand.Zone, carolTwo.Zone, aliceTwo.Zone }.Should().OnlyContain(z => z == ZoneType.Battlefield);
    }

    // CR 108.3, 109.5 — the history names the object, not who controls it: a
    // stolen Hellkite sweeps the player it hit, not its owner.
    [Fact]
    public async Task StolenHellkite_DestroysWhatThePlayerItHitControls_NotItsOwnersPermanents()
    {
        var hellkite = Put(Bob, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        var carolTwo = Put(Carol, "Grizzly Bears");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        _game.SetTurn(Alice);
        await Cast(Alice, "Zealous Conscripts", "4R", hellkite);
        hellkite.Controller.Should().BeSameAs(Alice);
        _game.Script(Alice).QueueX(2);
        _game.Script(Alice).QueuePriorityAt(StepStateType.PostCombatMain,
            _ => new PriorityAction.ActivateAbility(Sweep(hellkite), []));

        await Attack(1, (hellkite, Carol));

        carolTwo.Zone.Should().Be(ZoneType.Graveyard);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield, "Bob owns the Hellkite but was not dealt damage by it");
    }

    // CR 400.7 — a creature that left and came back is a new object.
    [Fact]
    public async Task Hellkite_BackFromExile_HasDealtNoCombatDamage()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        await Attack(1, (hellkite, Bob));

        await Cast(Alice, "Cloudshift", "W", hellkite);
        await SweepFor(hellkite, 2);

        bobTwo.Zone.Should().Be(ZoneType.Battlefield, "the Hellkite on the battlefield dealt no damage");
    }

    // CR 113.7a, 608.2h — the sweep is of the Hellkite that was activated.
    [Fact]
    public async Task Hellkite_BouncedInResponse_StillSweeps()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        await Attack(1, (hellkite, Bob));

        await ActivateSweep(hellkite, 2);
        await Cast(Bob, "Unsummon", "U", hellkite);

        hellkite.Zone.Should().Be(ZoneType.Hand);
        bobTwo.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 707.2 — a copy of the creature is another object with its own damage.
    [Fact]
    public async Task ACopyOfTheHellkite_HasItsOwnDamage()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var clone = (Permanent)_game.Place(Alice, "Clone", ZoneType.Hand);
        var bobTwo = Put(Bob, "Grizzly Bears");
        var carolTwo = Put(Carol, "Grizzly Bears");
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "3U");
        _game.Script(Alice).QueueFromBattlefield(hellkite);
        (await _game.CastAsync(Alice, clone)).Should().BeTrue();
        await _game.ResolveAsync();
        clone.GetEffectiveName().Should().Be("Steel Hellkite");

        await Attack(3, (hellkite, Carol), (clone, Bob));
        await SweepFor(hellkite, 2);

        carolTwo.Zone.Should().Be(ZoneType.Graveyard);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield, "the original dealt Bob no damage");

        await SweepFor(clone, 2);
        bobTwo.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 500, 514 — "this turn".
    [Fact]
    public async Task ADamagedPlayer_IsForgottenWhenTheNextTurnBegins()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        await Attack(1, (hellkite, Bob));

        await _game.RunTurnAsync(Bob, 2);

        await SweepFor(hellkite, 2);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 120.3 — damage dealt to a blocking creature is not damage dealt to its controller.
    [Fact]
    public async Task DamageToABlocker_CountsNoPlayer()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var blocker = Put(Bob, "Serra Angel");
        var bobTwo = Put(Bob, "Grizzly Bears");
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, hellkite)]));

        await Attack(1, (hellkite, Bob));
        await SweepFor(hellkite, 2);

        blocker.Zone.Should().Be(ZoneType.Graveyard, "it was dealt the damage");
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 120.3c — nor is damage dealt to their planeswalker.
    [Fact]
    public async Task DamageToAPlaneswalker_CountsNoPlayer()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var jace = (Planeswalker)_game.Enter(Bob, "Jace Beleren");
        var bobTwo = Put(Bob, "Grizzly Bears");

        await Attack(1, (hellkite, jace));
        await SweepFor(hellkite, 2);

        jace.Zone.Should().Be(ZoneType.Graveyard, "it was dealt the damage");
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 615 — prevented damage is not dealt.
    [Fact]
    public async Task PreventedDamage_CountsNoPlayer()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Grizzly Bears");
        _game.SetTurn(Alice);
        await Cast(Bob, "Fog", "G");

        await Attack(1, (hellkite, Bob));
        await SweepFor(hellkite, 2);

        Bob.LifeTotal.Should().Be(20);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 614, 615 — redirected damage was dealt to the new recipient.
    [Fact]
    public async Task RedirectedDamage_CountsNoPlayer()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var wall = Put(Bob, "Wall of Omens");
        var bobTwo = Put(Bob, "Grizzly Bears");
        // No card of the pool redirects all damage yet: the replacement is registered as one would be.
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, Bob),
            (intent, _) => intent with { TargetPlayer = null, TargetCreature = wall }));

        var wallItWas = wall.Ref;
        await Attack(1, (hellkite, Bob));
        await SweepFor(hellkite, 2);

        Bob.LifeTotal.Should().Be(20);
        _game.Services.TurnState.WasDealtDamageBy(wallItWas, hellkite.Ref, combat: true).Should().BeTrue();
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // "Combat damage": damage it deals outside combat counts does not count.
    [Fact]
    public async Task NoncombatDamage_DoesNotCount_ThoughTheHistoryHasIt()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bobTwo = Put(Bob, "Mind Stone");
        _game.SetTurn(Alice);
        await Cast(Alice, "Chandra's Ignition", "3RR", hellkite);

        Bob.LifeTotal.Should().Be(15);
        var turn = _game.Services.TurnState;
        turn.WasDealtDamageBy(Bob, hellkite.Ref, combat: false).Should().BeTrue();
        turn.WasDealtDamageBy(Bob, hellkite.Ref, combat: true).Should().BeFalse();
        await SweepFor(hellkite, 2);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 510.4 — first-strike and regular damage are each recorded under their own source.
    [Fact]
    public async Task EachSourcesCombatDamage_IsItsOwn()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var knight = Put(Alice, "Youthful Knight");
        var blocker = Put(Bob, "Serra Angel");
        var bobTwo = Put(Bob, "Grizzly Bears");
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, hellkite)]));

        await Attack(1, (hellkite, Bob), (knight, Bob));

        var turn = _game.Services.TurnState;
        turn.WasDealtDamageBy(Bob, knight.Ref, combat: true).Should().BeTrue();
        turn.WasDealtDamageBy(Bob, hellkite.Ref, combat: true).Should().BeFalse("it was blocked");
        await SweepFor(hellkite, 2);
        bobTwo.Zone.Should().Be(ZoneType.Battlefield, "another creature's damage is not the Hellkite's");
    }

    // CR 702.15b, 702.90b — lifelink adds life and infect deals poison counters instead
    // of life loss, but each is still damage dealt to the player (CR 120.3).
    [Fact]
    public async Task LifelinkAndInfectDamage_IsRecordedAsDamageDealt()
    {
        var nighthawk = Put(Alice, "Vampire Nighthawk");
        var elf = Put(Alice, "Glistener Elf");

        await Attack(1, (nighthawk, Bob), (elf, Carol));

        Alice.LifeTotal.Should().Be(22);
        Carol.PoisonCounters.Should().Be(1);
        Carol.LifeTotal.Should().Be(20);
        var turn = _game.Services.TurnState;
        turn.WasDealtDamageBy(Bob, nighthawk.Ref, combat: true).Should().BeTrue();
        turn.WasDealtDamageBy(Carol, elf.Ref, combat: true).Should().BeTrue();
        turn.PlayersDealtCombatDamageThisTurn.Should().Be(2);
    }

    // CR 800.4a — a player who has left is skipped; the game goes on.
    [Fact]
    public async Task APlayerWhoLeft_IsNotSwept()
    {
        var hellkite = Put(Alice, "Steel Hellkite");
        var bears = Put(Alice, "Grizzly Bears");
        var carolTwo = Put(Carol, "Grizzly Bears");
        await Attack(1, (hellkite, Bob), (bears, Carol));
        using (_game.Game.EnterScope()) _game.Game.Leave(Bob, LeaveReason.Conceded);

        await SweepFor(hellkite, 2);
        carolTwo.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 608.2h, 113.7a — damage from an ability whose source has since become a
    // new object is the old object's.
    [Fact]
    public async Task DamageFromASourceThatWasFlickeredInResponse_IsTheOldObjects()
    {
        var goblin = Put(Alice, "Spikeshot Goblin");
        var before = goblin.Ref;
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "R");
        var shot = goblin.Abilities.OfType<ActivatedAbility>().Single();
        (await _game.ActivateAsync(Alice, shot, Bob)).Should().BeTrue();

        await Cast(Alice, "Cloudshift", "W", goblin);

        Bob.LifeTotal.Should().Be(19);
        _game.Services.TurnState.WasDealtDamageBy(Bob, before, combat: false).Should().BeTrue();
        _game.Services.TurnState.WasDealtDamageBy(Bob, goblin.Ref, combat: false).Should().BeFalse();
    }
}
