using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ControlledCreatureEntryExploreProof : WholeLineProof<ControlledCreatureEntryExploreFamily>
{
    public override string PartitionOf(LineReading node) => ControlledCreatureEntryExploreFamily.Partition;

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Discovery fixture", TypeLine = "Enchantment", Layout = "normal",
    };

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["library top"] = scene.You.Zones.Library.CardsView[0];

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var fixture = CardDefinition.Enchantment("Discovery fixture", "{0}");
        if (!omitLine) fixture.WithAbility(Family.Define(node)!.Value[0]);
        scene.Game.Place(scene.You, DefinitionBuild.Build(fixture, scene.You));
        scene.Facts["reveals"] = scene.Game.Record<CardRevealedEvent>();
        scene.Facts["explores"] = scene.Game.Record<CreatureExploredEvent>();
        scene.Facts["entrant"] = await scene.Game.EnterAsync(scene.You, "Grizzly Bears");
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var top = Assert.IsAssignableFrom<ICard>(scene.Facts["library top"]);
        var entrant = Assert.IsAssignableFrom<Permanent>(scene.Facts["entrant"]);
        var reveal = Assert.Single(Assert.IsAssignableFrom<IEnumerable<CardRevealedEvent>>(scene.Facts["reveals"]));
        var explore = Assert.Single(Assert.IsAssignableFrom<IEnumerable<CreatureExploredEvent>>(scene.Facts["explores"]));
        Assert.Same(top, reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Same(scene.You, explore.Controller);
        Assert.Equal(entrant.Ref, explore.ExploredObject);
        Assert.Same(top, Assert.Single(scene.You.Zones.Hand.CardsView));
        Assert.Equal(0, entrant.Counters.Count(CounterType.PlusOnePlusOne));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "enters-opposing-creature" };
        yield return node with { Parameters = "enters-controlled-permanent" };
        yield return node with { Parameters = "enters-one-or-more-controlled-creatures" };
    }
}
