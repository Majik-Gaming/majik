using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"For each [permanent] your opponents control" counts those of both opponents at a table of three (CR 102.2,
/// 102.3) and none of the controller's own.</summary>
public sealed class ThreeSeatYourOpponentsCountTests
{
    private const OpponentWordings An = OpponentWordings.AnOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private Permanent Put(Player player, string name) => (Permanent)_game.Place(player, name);

    private async Task Cast(string name, string mana)
    {
        var card = _game.Place(Alice, name, ZoneType.Hand);
        _game.AddMana(Alice, mana);
        (await _game.CastAsync(Alice, card)).Should().BeTrue();
        await _game.ResolveAsync();
    }

    [Fact]
    [ThreeSeatProof("Riot Control", 1, An)]
    public async Task LifeForEachCreatureBothOpponentsControl()
    {
        Put(Alice, "Grizzly Bears");
        Put(Bob, "Grizzly Bears");
        Put(Bob, "Hill Giant");
        Put(Carol, "Grizzly Bears");
        var life = Alice.LifeTotal;

        await Cast("Riot Control", "2W");

        Alice.LifeTotal.Should().Be(life + 3);
    }

    [Fact]
    [ThreeSeatProof("Dockside Extortionist", 1, An)]
    public async Task TreasuresForTheArtifactsAndEnchantmentsOfBothOpponents()
    {
        Put(Alice, "Ornithopter");
        Put(Bob, "Ornithopter");
        Put(Carol, "Ornithopter");
        Put(Carol, "Glorious Anthem");

        _game.Enter(Alice, "Dockside Extortionist");
        await _game.ResolveAsync();

        Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token").Should().Be(3);
    }

    [Fact]
    [ThreeSeatProof("Pygmy Kavu", 1, An)]
    public async Task ACardForEachBlackCreatureBothOpponentsControl()
    {
        foreach (var player in new[] { Alice, Bob, Carol }) Put(player, "Walking Corpse");
        foreach (var _ in Enumerable.Range(0, 3)) _game.Place(Alice, "Forest", ZoneType.Library);
        var held = Alice.Zones.Hand.GetCards().Count();

        _game.Enter(Alice, "Pygmy Kavu");
        await _game.ResolveAsync();

        Alice.Zones.Hand.GetCards().Count().Should().Be(held + 2);
    }

    [Fact]
    [ThreeSeatProof("Sardian Avenger", 2, An)]
    public async Task ThePowerCountsTheArtifactsOfBothOpponents()
    {
        var avenger = Put(Alice, "Sardian Avenger");
        avenger.ClearSummoningSickness();
        Put(Alice, "Ornithopter");
        Put(Bob, "Ornithopter");
        Put(Carol, "Ornithopter");
        var printed = avenger.GetEffectivePower();
        var life = Bob.LifeTotal;
        _game.Place(Alice, "Forest", ZoneType.Library);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(avenger, Bob)]));

        await _game.RunTurnAsync(Alice);

        // CR 510.1a: unblocked, it deals damage equal to its power.
        Bob.LifeTotal.Should().Be(life - (printed + 2));
    }

    [Fact]
    [ThreeSeatProof("Sardian Avenger", 3, An)]
    public async Task TheDamageGoesToTheOpponentWhoseArtifactWasPutThere()
    {
        Put(Alice, "Sardian Avenger");
        var artifact = Put(Carol, "Ornithopter");
        var life = (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal);

        _game.Leave(artifact, ZoneType.Graveyard);
        await _game.ResolveAsync();

        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((life.Item1, life.Item2, life.Item3 - 1));
    }

    [Fact]
    [ThreeSeatProof("Viridian Lorebearers", 1, An)]
    public async Task TheBonusCountsTheArtifactsOfBothOpponents()
    {
        var bearers = Put(Alice, "Viridian Lorebearers");
        bearers.ClearSummoningSickness();
        var bears = Put(Alice, "Grizzly Bears");
        Put(Alice, "Ornithopter");
        Put(Bob, "Ornithopter");
        Put(Carol, "Ornithopter");
        _game.AddMana(Alice, "3G");

        (await _game.ActivateAsync(Alice, bearers.EffectiveAbilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single(), bears))
            .Should().BeTrue();
        await _game.ResolveAsync();

        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((4, 4));
    }
}
