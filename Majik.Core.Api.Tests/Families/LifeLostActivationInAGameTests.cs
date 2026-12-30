using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Activate only if an opponent lost life this turn and only once each turn", read from the printed line and
/// played (CR 602.5b, 400.7).</summary>
public sealed class LifeLostActivationInAGameTests
{
    [Fact]
    public async Task OnceAfterAnOpponentLostLife_AndAgainForANewObject()
    {
        using var game = new TestGame();
        var card = EmbeddedCardRepository.Shared.GetByName("Hired Claw")!;
        var family = new PutCountersActivationFamily();
        var line = PrintedLines.Of(card).First(printed => printed.Text.StartsWith("{1}{R}: ", StringComparison.Ordinal));
        var reading = family.Read(card, line);
        reading.Should().NotBeNull(line.Text);
        var claw = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Hired Claw", "{R}", 1, 2)
            .WithAbility((ActivatedAbilityDef)family.Define(reading!)!.Value[0]).Build(), game.Alice));
        async Task<bool> Activate()
        {
            game.AddMana(game.Alice, "RR");
            var done = await game.ActivateAsync(game.Alice, claw.Abilities.OfType<ActivatedAbility>().Single());
            if (done) await game.ResolveAsync();
            return done;
        }

        // Losing life yourself is not an opponent's loss.
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Alice);
        await game.ResolveAsync();
        (await Activate()).Should().BeFalse("no opponent has lost life (CR 602.5b)");

        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await game.ResolveAsync();
        (await Activate()).Should().BeTrue();
        claw.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        (await Activate()).Should().BeFalse("only once each turn");

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(claw, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(claw, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        (await Activate()).Should().BeTrue("a returned card is a new object (CR 400.7)");
    }
}
