using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class WatchedDepartureControllerInAGameTests
{
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 2, true)]
    public async Task MagneticMineDamagesTheLastControllerOfEachOtherArtifact(int seats, int artifacts, bool exile)
    {
        using var game = new TestGame(bob: new(), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var mine = CatalogueLine();
        var definition = CardDefinition.Artifact(mine.Name, mine.ManaCost!);
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(mine.OracleText!, mine, out _);
        Assert.NotNull(frame);
        var source = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition.WithAbility(frame).Build(), game.Bob));
        var stolen = Enumerable.Range(0, artifacts).Select(_ => (Permanent)game.Place(game.Alice, "Sol Ring")).ToArray();
        var controller = game.Players.Last();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        if (exile) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        using (game.Game.EnterScope())
        {
            foreach (var artifact in stolen)
                game.Services.Effects.Register(ControlEffects.Gain(artifact, controller));
            game.Services.Zones.MoveCardsTo([.. stolen.Append(source).Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
        }

        await game.ResolveAsync();

        foreach (var player in game.Players)
            Assert.Equal(life[player] - (player == controller && !exile ? 2 * artifacts : 0), player.LifeTotal);
    }

    private static CardEntity CatalogueLine() => new()
    {
        Name = "Magnetic Mine",
        TypeLine = "Artifact",
        ManaCost = "{4}",
        OracleText = "Whenever another artifact is put into a graveyard from the battlefield, this artifact deals 2 damage to that artifact's controller.",
    };
}
