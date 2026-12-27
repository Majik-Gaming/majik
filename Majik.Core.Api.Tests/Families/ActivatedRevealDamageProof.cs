using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ActivatedRevealDamageProof : WholeLineProof<ActivatedRevealDamageFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? "Fixture",
        TypeLine = "Creature",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
        foreach (var player in scene.Game.Players)
            for (var i = 0; i < 5; i++)
                scene.Game.Services.Zones.MoveCardTo(player.Zones.Library.CardsView[0], ZoneType.Graveyard);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var builder = CardDefinition.Creature(Host(node).Name, "{0}", 1, 1);
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value.Single());
        var source = game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice));
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        Assert.True(((Permanent)source).IsTapped);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.Equal(before[0].Life, after[0].Life);
        Assert.Equal(before[1].Life - 2, after[1].Life);
        Assert.Equal(["Grizzly Bears"], after[0].Hand);
        Assert.Equal(["Grizzly Bears"], after[1].Hand);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace("a random opponent", "target opponent", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("greatest mana value", "total mana value", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("then draws a card", "then you draw a card", StringComparison.Ordinal) };
    }
}
