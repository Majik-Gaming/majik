using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A permanent that gains a type, or a land that becomes a creature, until end of turn: what the rest of the
/// game then does with it, and what is left after cleanup (CR 205.1b, 302.6, 514.2, 613.1d).</summary>
public sealed class OneTurnTypeChangeInAGameTests
{
    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Forest")]
    public async Task ACoatedPermanent_IsAnArtifactUntilCleanup_AndCanBeShattered(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var coating = (Permanent)game.Place(game.Alice, "Liquimetal Coating");
        var coated = (Permanent)game.Place(game.Bob, name);
        var kept = CurrentCharacteristics.Types(coated).ToArray();

        (await game.ActivateAsync(game.Alice, coating.Abilities.OfType<ActivatedAbility>().Single(), coated)).Should().BeTrue();
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(coated, CardType.Artifact).Should().BeTrue();
        kept.Should().OnlyContain(type => CurrentCharacteristics.HasType(coated, type), "it keeps its other types (CR 205.1b)");
        await ScenarioKit.Cast(game, game.Alice, "Shatter", "RR", coated);
        await game.ResolveAsync();
        coated.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACoating_EndsAtCleanup()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var coating = (Permanent)game.Place(game.Alice, "Liquimetal Coating");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, coating.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(bears, CardType.Artifact).Should().BeTrue();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        CurrentCharacteristics.HasType(bears, CardType.Artifact).Should().BeFalse("the change lasts until end of turn (CR 514.2)");
    }

    [Fact]
    public async Task ACoatedTargetThatLeftAndCameBack_IsNotChanged()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var coating = (Permanent)game.Place(game.Alice, "Liquimetal Coating");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, coating.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();

        game.Leave(bears, ZoneType.Exile);
        game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(bears, CardType.Artifact).Should().BeFalse("it is a new object (CR 400.7, 608.2b)");
    }

    [Fact]
    public async Task ALandThatCameThisTurn_AttacksWithHaste_AndIsALandAgainAfterCleanup()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var speaker = (Permanent)game.Place(game.Alice, "Llanowar Loamspeaker");
        speaker.ClearSummoningSickness();
        var forest = (Permanent)await game.EnterAsync(game.Alice, "Forest");
        var animate = speaker.Abilities.OfType<ActivatedAbility>().Single(ability => ability is not IManaAbility);

        (await game.ActivateAsync(game.Alice, animate, forest)).Should().BeTrue();
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(forest, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasType(forest, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(forest, CardSubtype.Forest).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(forest, CardSubtype.Elemental).Should().BeTrue();
        forest.GetEffectivePower().Should().Be(3);
        forest.GetEffectiveToughness().Should().Be(3);
        forest.Abilities.OfType<IManaAbility>().Should().NotBeEmpty("it keeps its mana ability (CR 205.1b)");
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            eligible.Should().Contain(forest, "haste lets it attack the turn it came (CR 302.6)");
            return new CombatPlan([new AttackerDeclaration(forest, game.Bob)]);
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        game.Bob.LifeTotal.Should().Be(17);
        CurrentCharacteristics.HasType(forest, CardType.Creature).Should().BeFalse("the animation lasts until end of turn (CR 514.2)");
    }
}
