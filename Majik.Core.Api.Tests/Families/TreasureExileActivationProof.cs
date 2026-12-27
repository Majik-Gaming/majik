using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TreasureExileActivationProof : WholeLineProof<TreasureExileActivationFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture",
        TypeLine = "Artifact",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        game.SetTurn(scene.You);
        var builder = CardDefinition.Artifact(Host(node).Name, "{0}");
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value.Single());
        var card = game.Place(scene.You, DefinitionBuild.Build(builder.Build(), scene.You));
        var treasure = TokenFactory.CreateTreasure(scene.You, game.Services.Zones);
        var top = Assert.IsAssignableFrom<Card>(scene.You.Zones.Library.CardsView[0]);

        Assert.True(await game.ActivateAsync(scene.You, Assert.Single(card.Abilities.OfType<ActivatedAbility>())));
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, top.Zone);
        Assert.Same(scene.You, top.RuntimeExileCastAllowedCaster);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Assert.Equal(before[0].Exile + 1, after[0].Exile);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace("play", "cast", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("a Treasure", "an artifact", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("this turn", "until your next end step", StringComparison.Ordinal) };
    }
}
