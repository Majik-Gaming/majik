using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class BondersEnclaveInAGameTests
{
    [Fact]
    [Validates("Bonders' Enclave", 2)]
    public async Task DrawAbility_ChecksEffectivePowerOnActivation_AndDrawsAfterTheCreatureLeaves()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island"]), carol: new());
        var enclave = (Permanent)game.Place(game.Alice, "Bonders' Enclave");
        var courser = (Permanent)game.Place(game.Alice, "Centaur Courser");
        var visionary = (Permanent)game.Place(game.Alice, "Elvish Visionary");
        game.Place(game.Bob, "Shivan Dragon");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var unsummon = game.Place(game.Carol, "Unsummon", ZoneType.Hand);
        var draw = enclave.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "3G");
        game.AddMana(game.Carol, "U");

        courser.GetEffectivePower().Should().Be(3);
        (await game.ActivateAsync(game.Alice, draw)).Should().BeFalse("only Bob controls a creature with power 4 or greater");
        enclave.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(4);

        (await game.CastAsync(game.Alice, growth, visionary)).Should().BeTrue();
        await game.ResolveAsync();
        visionary.GetEffectivePower().Should().Be(4, "CR 613.4c: the activation reads power after the pump");
        game.Alice.ManaPool.Total.Should().Be(3);

        (await game.ActivateAsync(game.Alice, draw)).Should().BeTrue();
        enclave.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0, "CR 602.2b: pay {3} and tap during activation");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty("the draw ability is on the stack");
        (await game.CastAsync(game.Carol, unsummon, visionary)).Should().BeTrue();
        await game.ResolveAsync();

        visionary.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Select(card => card.Name).Should().BeEquivalentTo(
            ["Elvish Visionary", "Forest"],
            "CR 602.2: the restriction was satisfied on activation, and the ability still draws after the creature leaves");
        game.Alice.Zones.Library.GetCards().Should().ContainSingle().Which.Name.Should().Be("Island");
    }
}
