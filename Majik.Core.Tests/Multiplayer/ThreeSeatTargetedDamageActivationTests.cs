using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Activated lines that name an opponent, at a table of three (CR 102.2, 115.1, 602.2b): both opponents
/// are offered, the controller is not, and only the chosen third seat is affected.</summary>
public class ThreeSeatTargetedDamageActivationTests
{
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private (Permanent Source, ActivatedAbility Ability) Put(string name, string mana)
    {
        var source = (Permanent)_game.Place(Alice, name);
        source.ClearSummoningSickness();
        _game.SetTurn(Alice);
        _game.AddMana(Alice, mana);
        return (source, source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility));
    }

    [Theory]
    [ThreeSeatCase("Deadeye Duelist", 2, Target, "1", 1)]
    [ThreeSeatCase("Razortip Whip", 1, Target, "1", 1)]
    [ThreeSeatCase("Runebound Wolf", 1, Target, "3R", 1)]
    [ThreeSeatCase("Sorcerer of the Fang", 1, Target, "5B", 2)]
    [ThreeSeatCase("Zealot of the God-Pharaoh", 1, Target, "4R", 2)]
    public async Task OnlyTheTargetedOpponentIsDealtDamage(string card, string mana, int damage)
    {
        var (_, ability) = Put(card, mana);

        (await _game.ActivateAsync(Alice, ability, Carol)).Should().BeTrue();
        await _game.ResolveAsync();

        _game.Script(Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.OfType<Player>().Should().BeEquivalentTo([Bob, Carol]);
        Carol.LifeTotal.Should().Be(20 - damage);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Witch Hunter", 2, OpponentWordings.AnOpponent)]
    public async Task WitchHunter_ReturnsACreatureOfEitherOpponentAndOfNoOtherPlayer()
    {
        var mine = (Permanent)_game.Place(Alice, "Grizzly Bears");
        var bobs = (Permanent)_game.Place(Bob, "Grizzly Bears");
        var carols = (Permanent)_game.Place(Carol, "Grizzly Bears");
        var hunter = (Permanent)_game.Place(Alice, "Witch Hunter");
        hunter.ClearSummoningSickness();
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "1WW");
        var ability = hunter.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.TargetRequests[0].Description.Contains("opponent controls"));

        (await _game.ActivateAsync(Alice, ability, carols)).Should().BeTrue();
        await _game.ResolveAsync();

        _game.Script(Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new object[] { bobs, carols });
        carols.Zone.Should().Be(Majik.Core.Zones.ZoneType.Hand);
        bobs.Zone.Should().Be(Majik.Core.Zones.ZoneType.Battlefield);
        mine.Zone.Should().Be(Majik.Core.Zones.ZoneType.Battlefield);
    }
}
