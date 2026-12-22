using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

/// <summary>A bot chooses the protection that answers the threat (CR 702.16, 608.2d).</summary>
public sealed class ProtectionChoiceBotTests
{
    [Fact]
    public async Task ABotChoosesTheColorOfTheSpellOnTheStack()
    {
        using var game = new TestGame();
        var mother = (Permanent)game.Place(game.Alice, "Mother of Runes");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Mountain");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, bears)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        await game.ResolveAsync();

        bears.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality).Should().Equal("red");
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task ABotAnswersTheSpellThatResolvesNext()
    {
        using var game = new TestGame();
        var mother = (Permanent)game.Place(game.Alice, "Mother of Runes");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var growth = game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Bob);

        game.AddMana(game.Bob, "G");
        (await game.CastAsync(game.Bob, growth, elves)).Should().BeTrue();
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, bears)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        await game.ResolveAsync();

        bears.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality).Should().Equal("red");
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ABotChoosesTheColorOfTheOpposingCreaturesAtThreeSeats()
    {
        using var game = new TestGame(carol: new());
        var mother = (Permanent)game.Place(game.Alice, "Mother of Runes");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Savannah Lions");
        game.Place(game.Carol, "Craw Wurm");

        (await game.ActivateAsync(game.Alice, mother.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        await game.ResolveAsync();

        bears.Abilities.OfType<ProtectionAbility>().Select(a => a.Quality).Should().Equal("green");
    }
}
