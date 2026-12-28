using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays a basic tap-and-mana activation while the printed activations still need other clauses (CR 602.2b).</summary>
public sealed class WholeHandRedrawActivationProof : WholeLineProof<ActivatedWholeHandRedrawFamily>, INodeProof<LineReading>
{
    private const string Line = "{2}, {T}: Discard your hand, then draw four cards.";

    internal LineReading Example => Assert.IsType<LineReading>(Family.Read(HostOf(Line), Line));

    IEnumerable<LineReading> INodeProof<LineReading>.Cases => [.. PoolReadings, Example];

    protected override CardEntity Host(LineReading node) => HostOf(Family.TryRender(node));

    private static CardEntity HostOf(string? line) => new() { Name = "Redraw fixture", TypeLine = "Artifact", OracleText = line };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Game.Place(scene.You, "Mountain", ZoneType.Hand);
        for (var i = 0; i < 8; i++) scene.Game.Place(scene.You, "Forest", ZoneType.Library);
        scene.Game.AddMana(scene.You, "CC");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var fixture = CardDefinition.Artifact(Host(node).Name, "");
        if (!omitLine) fixture.WithAbility(Assert.IsType<ActivatedAbilityDef>(Family.From(node)));
        var source = scene.Game.Place(scene.You, DefinitionBuild.Build(fixture.Build(), scene.You));
        if (source.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } ability)
        {
            Assert.True(await scene.Game.ActivateAsync(scene.You, ability));
            await scene.Game.ResolveAsync();
        }
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.Equal(before[0].Library - 4, after[0].Library);
        Assert.Equal(4, after[0].Hand.Count);
        Assert.Contains("Mountain", after[0].Graveyard);
        Assert.Equal(before[1].Library, after[1].Library);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        [node with { Parameters = node.Parameters.Replace("four cards", "five cards", StringComparison.Ordinal) }];
}
