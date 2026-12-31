using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    private static bool LosesXBeforeCreatingTappedArtifacts(string words) =>
        words.StartsWith("You lose X life and create X tapped Powerstone tokens.", StringComparison.Ordinal)
        && words.Contains("for each artifact you control", StringComparison.Ordinal);

    private static async Task PlayArtifactCountedXSteps(CardEntity row, string words, int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var life = you.LifeTotal;
        game.Place(you, "Mind Stone");
        game.Place(game.Bob, "Mind Stone");
        var creatures = game.Players.Select(player => (Permanent)game.Place(player, "Craw Wurm")).ToArray();
        var beforeTokens = new List<(int Powerstones, int Toughness)>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            if (change.Player == you && change.NewLife < change.PreviousLife)
                beforeTokens.Add((Powerstones().Count(), creatures[0].GetEffectiveToughness()));
        });

        var spell = CardImplementation.IsPlayable(row, out _)
            ? game.Place(you, row.Name, ZoneType.Hand)
            : game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Sorcery("Fixture", row.ManaCost!)
                .WithSpell(Family.DefineSpell(Family.Read(row, PrintedLines.Of(row).Single(line => line.Text == words))!)!)
                .Build(), you), ZoneType.Hand);
        const int x = 2;
        var fixedMana = SpellLines.Mana(row.ManaCost?.Replace("{X}", "", StringComparison.Ordinal));
        await ScenarioKit.CastForX(game, you, spell, x, $"CC{fixedMana}");
        await game.ResolveAsync();

        // CR 608.2c, 608.2h: pay the life and make the tokens before counting just this player's artifacts.
        Assert.Equal(x, life - you.LifeTotal);
        Assert.Equal((0, 4), Assert.Single(beforeTokens));
        var stones = Powerstones().ToArray();
        Assert.Equal(x, stones.Length);
        Assert.All(stones, stone => Assert.True(stone.IsTapped));
        Assert.All(creatures, creature => Assert.Equal(1, creature.GetEffectiveToughness()));

        IEnumerable<Permanent> Powerstones() => you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(permanent => permanent.IsToken && permanent.HasSubtype(CardSubtype.Powerstone));
    }
}
