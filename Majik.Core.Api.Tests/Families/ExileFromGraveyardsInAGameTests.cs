using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards exiled from graveyards by the shared instructions, read from their printed lines and played in games
/// (CR 404.2, 608.2b, 701.13a).</summary>
public sealed class ExileFromGraveyardsInAGameTests
{
    // The card as the generator writes it from its printed lines, beside whatever else is registered for it.
    private static IReadOnlyDictionary<string, CardDefinition> Generated(params string[] names)
    {
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var name in names)
        {
            var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
            result.Card.Should().NotBeNull(name + ": " + string.Join(", ", result.Refusals));
            DefinitionSource.Write(result.Card!).Should().NotBeEmpty();
            definitions[name] = result.Card!.Definition;
        }

        return definitions;
    }

    [Theory]
    [InlineData("Grizzly Bears", 1)]
    [InlineData("Lightning Bolt", 0)]
    public async Task ScavengingOoze_ExilesACreatureCard_AndGrows(string name, int reward)
    {
        using var game = new TestGame(carol: new(), dave: new(), definitions: Generated("Scavenging Ooze"));
        var ooze = (Permanent)game.Place(game.Alice, "Scavenging Ooze");
        var chosen = game.Place(game.Players.Last(), name, ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Elvish Mystic", ZoneType.Graveyard);
        game.AddMana(game.Alice, "G");

        (await game.ActivateAsync(game.Alice, ooze.Abilities.OfType<ActivatedAbility>().Single(), chosen)).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Exile);
        other.Zone.Should().Be(ZoneType.Graveyard);
        ooze.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(reward);
        game.Alice.LifeTotal.Should().Be(20 + reward);
    }

    [Theory]
    [InlineData("Scavenging Ooze")]
    [InlineData("Cling to Dust")]
    [InlineData("Relic of Progenitus")]
    [InlineData("Scavenger Grounds")]
    [InlineData("Soul-Guide Lantern")]
    [InlineData("Heritage Reclamation")]
    [InlineData("Territorial Kavu")]
    [InlineData("Rest in Peace")]
    public void Generator_WritesTheCardFromItsLines(string name) => Generated(name).Should().ContainKey(name);
}
