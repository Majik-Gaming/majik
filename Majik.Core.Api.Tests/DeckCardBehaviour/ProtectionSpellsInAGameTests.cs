using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ProtectionSpellsInAGameTests
{
    [Fact]
    [Validates("Tamiyo's Safekeeping", 1)]
    public async Task Safekeeping_ProtectsTheChosenArtifactAndGainsTwoLife()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var artifact = (Permanent)game.Place(game.Alice, "Mind Stone");
        var bystander = (Permanent)game.Place(game.Alice, "Sol Ring");
        var naturalize = game.Place(game.Bob, "Naturalize", ZoneType.Hand);
        var safekeeping = game.Place(game.Alice, "Tamiyo's Safekeeping", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        game.AddMana(game.Bob, "1G");
        game.AddMana(game.Alice, "G");

        (await game.CastAsync(game.Bob, naturalize, artifact)).Should().BeTrue();
        (await game.CastAsync(game.Alice, safekeeping, artifact)).Should().BeTrue();
        await game.ResolveAsync();

        artifact.Zone.Should().Be(ZoneType.Battlefield);
        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal, "CR 608.2b and 702.11b");
        artifact.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        artifact.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        bystander.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        bystander.HasEffectiveKeyword("Indestructible").Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(22);

        var ownNaturalize = game.Place(game.Alice, "Naturalize", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, ownNaturalize, artifact)).Should().BeTrue();
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Battlefield, "CR 702.12b: indestructible protects the artifact from its controller's spell");

        await game.RunTurnAsync(game.Alice, turn: 1);

        artifact.HasEffectiveKeyword("Hexproof").Should().BeFalse("CR 514.2: the grant ends at cleanup");
        artifact.HasEffectiveKeyword("Indestructible").Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public async Task Safekeeping_TargetLeavesAndTheCasterDoesNotGainLife()
    {
        using var game = new TestGame();
        var target = game.Place(game.Alice, "Grizzly Bears");
        var safekeeping = game.Place(game.Alice, "Tamiyo's Safekeeping", ZoneType.Hand);
        var unsummon = game.Place(game.Bob, "Unsummon", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        game.AddMana(game.Alice, "G");
        game.AddMana(game.Bob, "U");

        (await game.CastAsync(game.Alice, safekeeping, target)).Should().BeTrue();
        (await game.CastAsync(game.Bob, unsummon, target)).Should().BeTrue();
        await game.ResolveAsync();

        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal, "CR 608.2b");
        target.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [Validates("Snakeskin Veil", 1)]
    public async Task Veil_GrantsTemporaryHexproofAndKeepsTheCounter()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var veil = game.Place(game.Alice, "Snakeskin Veil", ZoneType.Hand);
        game.AddMana(game.Alice, "G");

        (await game.CastAsync(game.Alice, veil, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "CR 122.1a");

        await game.RunTurnAsync(game.Alice, turn: 1);

        target.HasEffectiveKeyword("Hexproof").Should().BeFalse("CR 514.2");
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }
}
