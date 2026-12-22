using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.Layers.LayerBoard;

namespace Majik.Core.Tests.Layers;

/// <summary>A creature's own static ability under a condition, as data: the condition is its source's membership of the
/// effect, decided when the effect's first part applies (CR 604.1, 611.3a, 613.6).</summary>
public sealed class ConditionalSelfStaticPositionsTests
{
    private static ObjectCharacteristics Bearer(ObjectFilter when, params LayerPart[] parts) =>
        Creature("Fixture Bearer", 3, 5).WithAbilities(Static(Selector.SourceMatching(when), parts));

    private static readonly ObjectFilter AnArtifact = ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Artifact));

    [Fact]
    public void TheConditionSeesATypeALowerLayerGives()
    {
        var board = new LayerBoard();
        var bearer = board.Add(board.Alice, Bearer(AnArtifact, Gets(2, 2), Has("Flying")));
        var bears = board.Add(board.Alice, GrizzlyBears);
        Assert.Equal((3, 5), board.Compute()[bearer].PowerToughness());

        board.ResolveOn(board.Alice, bears, IsAlso(CardType.Artifact));

        var view = board.Compute();
        Assert.Equal((5, 7), view[bearer].PowerToughness());
        Assert.True(view[bearer].HasKeyword("Flying"));
    }

    [Fact]
    public void ALaterPartAppliesAfterTheFirstMadeTheConditionFalse()
    {
        var board = new LayerBoard();
        var bearer = board.Add(board.Alice, Bearer(!ObjectFilter.HasKeyword("Flying"), Has("Flying"), Gets(2, 2)));

        var view = board.Compute();

        Assert.True(view[bearer].HasKeyword("Flying"));
        Assert.Equal((5, 7), view[bearer].PowerToughness());
    }

    [Fact]
    public void LosingAllAbilitiesLeavesNeitherPart()
    {
        var board = new LayerBoard();
        var bearer = board.Add(board.Alice, Bearer(AnArtifact, Gets(2, 2), Has("Flying")));
        board.Add(board.Alice, Ornithopter);
        board.Add(board.Alice, DressDown);

        var view = board.Compute();

        Assert.False(view[bearer].HasKeyword("Flying"));
        Assert.Equal((3, 5), view[bearer].PowerToughness());
    }
}
