using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 102.2, 115.1, 508.5 — triggered damage that names an opponent or the defending player, at a table of
/// three. Carol, the third seat, is the one a "first other player" shortcut never reaches.</summary>
public class ThreeSeatDamageTriggerTests
{
    private readonly TestGame _game = new(alice: new(Deck: ["Island", "Island"]), carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private Permanent Put(Player owner, string name) => (Permanent)_game.Place(owner, name);

    private Task Aim(object target)
    {
        _game.Script(Alice).QueueTargets([target]);
        return _game.ResolveAsync();
    }

    private void OnlyCarolLost(int life)
    {
        Carol.LifeTotal.Should().Be(20 - life);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Cinder Hellion", 2, OpponentWordings.TargetOpponent)]
    public async Task CinderHellion_DamagesTheTargetedOpponent()
    {
        _game.Enter(Alice, "Cinder Hellion");

        await Aim(Carol);

        OnlyCarolLost(2);
    }

    [Fact]
    [ThreeSeatProof("Raphael, Tough Turtle", 1, OpponentWordings.TargetOpponent)]
    public async Task Raphael_DamagesTheTargetedOpponent()
    {
        Put(Alice, "Raphael, Tough Turtle");
        _game.Enter(Alice, "Grizzly Bears");

        await Aim(Carol);

        OnlyCarolLost(1);
    }

    [Fact]
    [ThreeSeatProof("Shocking Sharpshooter", 2, OpponentWordings.TargetOpponent)]
    public async Task ShockingSharpshooter_DamagesTheTargetedOpponent()
    {
        Put(Alice, "Shocking Sharpshooter");
        _game.Enter(Alice, "Grizzly Bears");

        await Aim(Carol);

        OnlyCarolLost(1);
    }

    [Fact]
    [ThreeSeatProof("Fire-Omen Crane", 2, OpponentWordings.AnOpponent)]
    public async Task FireOmenCrane_DamagesACreatureOfEitherOpponent()
    {
        var crane = (Creature)Put(Alice, "Fire-Omen Crane");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Hill Giant");
        var offered = new List<object>();
        _game.Script(Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates);
            return [carols];
        };
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(crane, Bob)]));
        var dealt = _game.Record<DamageDealtEvent>();

        await _game.RunTurnAsync(Alice);

        offered.Should().BeEquivalentTo(new object[] { bobs, carols });
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        Carol.LifeTotal.Should().Be(20);
        dealt.Should().ContainSingle(hit => ReferenceEquals(hit.TargetCard, carols)).Which.Amount.Should().Be(1);
        dealt.Should().NotContain(hit => ReferenceEquals(hit.TargetCard, bobs));
    }

    [Fact]
    [ThreeSeatProof("Shuttle Crew", 2, OpponentWordings.AnOpponent)]
    public async Task ShuttleCrew_DamagesATappedCreatureOfEitherOpponent()
    {
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Hill Giant");
        using (_game.Game.EnterScope())
        {
            bobs.Tap();
            carols.Tap();
        }

        var offered = new List<object>();
        _game.Script(Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates);
            return [carols];
        };
        _game.Enter(Alice, "Shuttle Crew");

        await _game.ResolveAsync();

        offered.Should().BeEquivalentTo(new object[] { bobs, carols });
        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Weaver of Lightning", 2, OpponentWordings.AnOpponent)]
    public async Task WeaverOfLightning_DamagesACreatureOfEitherOpponent()
    {
        Put(Alice, "Weaver of Lightning");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Hill Giant");
        var offered = new List<object>();
        _game.Script(Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates);
            return [carols];
        };
        _game.AddMana(Alice, "R");

        (await _game.CastAsync(Alice, _game.Place(Alice, "Shock", ZoneType.Hand), Bob)).Should().BeTrue();
        await _game.ResolveAsync();

        offered.Should().BeEquivalentTo(new object[] { bobs, carols });
        carols.MarkedDamage.Should().Be(1);
        bobs.MarkedDamage.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("Falkenrath Perforator", 1, OpponentWordings.DefendingPlayer)]
    public async Task FalkenrathPerforator_DamagesTheAttackedPlayer()
    {
        var perforator = (Creature)Put(Alice, "Falkenrath Perforator");
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(perforator, Carol)]));

        await _game.RunTurnAsync(Alice);

        // 1 from the ability and 2 of combat damage.
        OnlyCarolLost(3);
    }
}
