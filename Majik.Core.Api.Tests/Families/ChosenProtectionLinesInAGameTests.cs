using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Target creature you control gains protection from the color of your choice until end of turn" and its longer
/// forms, read from the printed line and played: the controller chooses as the ability resolves (CR 608.2d, 702.16).</summary>
public sealed class ChosenProtectionLinesInAGameTests
{
    private static ActivatedAbilityDef Read(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new SimpleActivationFamily();
        var line = PrintedLines.Of(card).First(printed => printed.Text.StartsWith("{T}: ", StringComparison.Ordinal));
        var reading = family.Read(card, line);
        reading.Should().NotBeNull(line.Text);
        return (ActivatedAbilityDef)family.Define(reading!)!.Value[0];
    }

    private static Permanent Bearer(TestGame game, Majik.Core.Players.Player you, string name) => game.Place(you,
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature(name, "{W}", 1, 1).WithAbility(Read(name)).Build(), you));

    [Theory]
    [InlineData("Mother of Runes", "Red", true)]
    [InlineData("Mother of Runes", "Blue", false)]
    [InlineData("Giver of Runes", "Red", true)]
    public async Task ProtectsWithTheChosenColor(string name, string answer, bool survives)
    {
        using var game = new TestGame();
        var source = Bearer(game, game.Alice, name);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueChoice(options => [.. options.Where(option => option.ToString() == answer)]);

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), bears)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Contain(bears);
        await game.ResolveAsync();

        Protection.HasProtectionFromColor(bears, ManaColor.Red).Should().Be(answer == "Red");
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        game.Script(game.Bob).TargetRequestsSeen[^1].LegalCandidates.Contains(bears).Should().Be(!survives,
            "a protected creature is no target (CR 702.16b)");
    }
}
