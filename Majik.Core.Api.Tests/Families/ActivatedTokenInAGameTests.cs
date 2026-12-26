using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Printed activations that create tokens, on the points their costs and restrictions turn on (CR 602).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ActivatedTokenInAGameTests
{
    private static ActivatedAbility Tokens(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static bool Offered(TestGame game, Player player, ActivatedAbility ability) =>
        PriorityLegalActions.Build(game.Context(player), game.Services.Effects)
            .ActivatableAbilities.Any(item => item.AbilityId == ability.Id);

    private static int Count(Player player, string name) =>
        player.Zones.Battlefield.CardsView.Count(card => card.Name == name);

    // CR 111.4, 205.3b, 205.3m: a subtype can include a space or punctuation.
    [Theory]
    [InlineData("Time Lord Soldier")]
    [InlineData("C'tan")]
    [InlineData("Vau-N'Akat")]
    public Task TheTokenKeepsEachPrintedSubtype(string subtypes)
    {
        var line = $"{{1}}: Create a 1/1 blue {subtypes} creature token.";
        var card = new CardEntity { Name = "Token fixture", TypeLine = "Artifact", OracleText = line };
        var reading = new SimpleActivationFamily().Read(card, line);
        Assert.NotNull(reading);
        return ProofRunner.For(new SimpleActivationProof()).Baseline(reading);
    }

    // CR 602.2b, 601.2h, 113.7a: the source is gone before the ability resolves.
    [Fact]
    public async Task ASacrificedSourceIsPaidFirstAndTheAbilityStillResolves()
    {
        using var game = new TestGame();
        var herald = (Permanent)game.Place(game.Alice, "Centaur's Herald");
        game.AddMana(game.Alice, "2G");

        (await game.ActivateAsync(game.Alice, Tokens(herald))).Should().BeTrue();
        herald.Zone.Should().Be(ZoneType.Graveyard);
        Count(game.Alice, "Centaur Token").Should().Be(0);
        await game.ResolveAsync();
        Count(game.Alice, "Centaur Token").Should().Be(1);
    }

    // CR 302.6: {T} waits for a creature, not for a noncreature artifact.
    [Fact]
    public async Task ATapCostWaitsOnlyForACreature()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        // Cast this turn, so that it has not been under its controller's control since the turn began.
        var card = game.Place(game.Alice, "Selesnya Evangel", ZoneType.Hand);
        game.AddMana(game.Alice, "GW");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        var creature = (Permanent)card;
        var artifact = (Permanent)game.Place(game.Alice, "Whirlermaker");
        game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "4");

        Offered(game, game.Alice, Tokens(creature)).Should().BeFalse();
        Offered(game, game.Alice, Tokens(artifact)).Should().BeTrue();
    }

    // CR 701.21a: "another" leaves the source out, and the token made may pay the next activation.
    [Fact]
    public async Task SacrificeAnotherTakesTheTokenItMadeAndNeverTheSource()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var extruder = (Permanent)game.Place(game.Alice, "Legion Extruder");
        game.AddMana(game.Alice, "2");
        Offered(game, game.Alice, Tokens(extruder)).Should().BeFalse("there is no other artifact");

        var fodder = (Permanent)game.Place(game.Alice, "Ornithopter");
        (await game.ActivateAsync(game.Alice, Tokens(extruder))).Should().BeTrue();
        fodder.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        Count(game.Alice, "Golem Token").Should().Be(1);

        extruder.Untap();
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, Tokens(extruder))).Should().BeTrue();
        await game.ResolveAsync();
        extruder.Zone.Should().Be(ZoneType.Battlefield);
        Count(game.Alice, "Golem Token").Should().Be(1, "the first token paid for the second");
    }

    // CR 602.5d, at two and four seats.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ASorcerySpeedActivationIsNotOfferedAtInstantSpeed(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var table = new TestGame();
        table.Players.Should().HaveCount(seats);
        var land = (Permanent)table.Place(table.Alice, "Cradle of the Accursed");
        table.AddMana(table.Alice, "3");

        table.SetTurn(table.Alice, StepStateType.Upkeep);
        Offered(table, table.Alice, land.Abilities.OfType<ActivatedAbility>().Single()).Should().BeFalse();
        table.SetTurn(table.Bob);
        Offered(table, table.Alice, land.Abilities.OfType<ActivatedAbility>().Single()).Should().BeFalse();
        table.SetTurn(table.Alice);
        Offered(table, table.Alice, land.Abilities.OfType<ActivatedAbility>().Single()).Should().BeTrue();
    }
}
