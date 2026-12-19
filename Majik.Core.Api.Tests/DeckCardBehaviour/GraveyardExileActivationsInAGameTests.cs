using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GraveyardExileActivationsInAGameTests
{
    [Theory]
    [InlineData("Grizzly Bears", 1)]
    [InlineData("Lightning Bolt", 0)]
    [Validates("Scavenging Ooze", 1)]
    public async Task Ooze_ExilesTheChosenCard_AndRewardsOnlyACreatureCard(string name, int creatureReward)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var fourthSeat = game.Players.Last();
        var chosen = game.Place(fourthSeat, name, ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Elvish Mystic", ZoneType.Graveyard);
        var ability = ooze.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "G");

        (await game.ActivateAsync(game.Alice, ability, chosen)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0, "CR 602.2b: the activation pays {G}");
        chosen.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Exile);
        other.Zone.Should().Be(ZoneType.Graveyard);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(creatureReward);
        game.Alice.LifeTotal.Should().Be(20 + creatureReward);
        fourthSeat.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ooze_TheFiringGainsLifeAfterTheSourceLeaves(bool returns)
    {
        using var game = new TestGame();
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var chosen = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var responder = returns ? game.Alice : game.Bob;
        var response = game.Place(responder, returns ? "Cloudshift" : "Unsummon", ZoneType.Hand);
        var ability = ooze.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "G");
        game.AddMana(responder, returns ? "W" : "U");

        (await game.ActivateAsync(game.Alice, ability, chosen)).Should().BeTrue();
        (await game.CastAsync(responder, response, ooze)).Should().BeTrue();
        await game.ResolveAsync();

        ooze.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Hand);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "CR 400.7: the card is a different object");
        chosen.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(21, "CR 113.7a: the ability resolves after its source leaves");
    }

    [Fact]
    public async Task Ooze_NoCountersOrLifeWhenTheTargetLeavesFirst()
    {
        using var game = new TestGame();
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var opponent = (Permanent)game.Place(game.Bob, "Scavenging Ooze");
        var chosen = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "G");
        game.AddMana(game.Bob, "G");

        (await game.ActivateAsync(game.Alice, ooze.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        (await game.ActivateAsync(game.Bob, opponent.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Exile);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "CR 608.2b: its only target left the graveyard");
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(21);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Scavenger Grounds", 2)]
    public async Task Grounds_PaysTheChosenDesert_ThenExilesEveryGraveyard(bool sacrificesItself)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var grounds = (Permanent)game.Place(game.Alice, "Scavenger Grounds");
        var secondDesert = (Permanent)game.Place(game.Alice, "Desert of the Indomitable");
        var sacrificed = sacrificesItself ? grounds : secondDesert;
        var kept = sacrificesItself ? secondDesert : grounds;
        var cards = game.Players.Select(player => game.Place(player, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        var sweep = grounds.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueChoice(_ => [sacrificed]);

        (await game.ActivateAsync(game.Alice, sweep)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        sacrificed.Zone.Should().Be(ZoneType.Graveyard, "the Desert was sacrificed during activation");
        kept.Zone.Should().Be(ZoneType.Battlefield);
        if (!sacrificesItself) grounds.IsTapped.Should().BeTrue();
        cards.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);

        await game.ResolveAsync();

        cards.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        sacrificed.Zone.Should().Be(ZoneType.Exile);
        game.Players.Should().OnlyContain(player => player.Zones.Graveyard.Count == 0);
    }
}
