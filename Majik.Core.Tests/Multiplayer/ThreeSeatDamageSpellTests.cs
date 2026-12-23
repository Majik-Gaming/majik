using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Target opponent or planeswalker" damage spells at a table of three (CR 102.2, 115.1a): every opponent is offered,
/// the caster is not.</summary>
public class ThreeSeatDamageSpellTests
{
    private readonly TestGame _game = new(carol: new());

    [Fact]
    [ThreeSeatProof("Burning Fields", 1, OpponentWordings.TargetOpponent)]
    public Task BurningFields_DamagesTheTargetedOpponent() => Plays("Burning Fields", "{4}{R}", 5);

    [Fact]
    [ThreeSeatProof("Searing Flesh", 1, OpponentWordings.TargetOpponent)]
    public Task SearingFlesh_DamagesTheTargetedOpponent() => Plays("Searing Flesh", "{6}{R}", 7);

    [Fact]
    [ThreeSeatProof("Inferno Jet", 1, OpponentWordings.TargetOpponent)]
    public Task InfernoJet_DamagesTheTargetedOpponent() => Plays("Inferno Jet", "{5}{R}", 6);

    private async Task Plays(string name, string mana, int amount)
    {
        var (alice, bob, carol) = (_game.Alice, _game.Bob, _game.Carol);
        var card = _game.Place(alice, name, ZoneType.Hand);
        _game.AddMana(alice, mana);

        (await _game.CastAsync(alice, card, carol)).Should().BeTrue();
        await _game.ResolveAsync();

        var request = _game.Script(alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        request.LegalCandidates.Should().BeEquivalentTo(new object[] { bob, carol });
        (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal).Should().Be((20, 20, 20 - amount));
    }
}
