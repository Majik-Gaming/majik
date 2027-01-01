using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.Layers.LayerBoard;

namespace Majik.Core.Tests.Layers;

[Trait("Category", "LayerEngine")]
public sealed class CopyLayerScaleTests
{
    [Theory]
    [InlineData(866)]
    [InlineData(1732)]
    public void LockedCopiesDoNotCompareTheirOrderPairwise(int copies)
    {
        var board = new LayerBoard();
        var island = board.Add(board.Alice, Basic(CardSubtype.Island));
        var original = Creature("Original", 0, 1).WithAbilities(Keyword("CantBlock"));
        board.Add(board.Bob, original);

        var copy = new LayerPart.Copy(CopySpec.Of(original));
        var tokens = new ObjectRef[copies];
        for (var i = 0; i < tokens.Length; i++)
        {
            tokens[i] = board.Add(board.Bob, original);
            board.ResolveOn(board.Bob, tokens[i], copy);
        }

        // A later copy of an existing copy still wins, even when the
        // projection supplies its effects out of timestamp order (CR 613.7).
        var latest = new LayerPart.Copy(CopySpec.Of(Ornithopter));
        board.ResolveOn(board.Alice, tokens[0], latest);

        var view = LayerEngine.Compute(board.State, board.Effects.Reverse().ToArray(), out var work);

        view[tokens[0]].Name.Should().Be(Ornithopter.Name);
        view[tokens[0]].Controller.Should().Be(board.Bob);
        view[tokens[1]].Keywords.Should().Contain("CantBlock");
        view[island].Subtypes.Should().Contain(CardSubtype.Island);
        work.Pairs.Should().Be(0, "the created copies use fixed snapshots and locked recipients");
    }

    [Fact]
    public void ACopyCanIntroduceAnotherEffectInItsOwnLayer()
    {
        var board = new LayerBoard();
        var first = board.Add(board.Alice, GrizzlyBears);
        var second = board.Add(board.Alice, GrizzlyBears);
        var canCopy = GrizzlyBears.WithAbilities(Static(Selector.Source,
            new LayerPart.Copy(CopySpec.Of(Ornithopter))));
        board.ResolveOn(board.Alice, first, new LayerPart.Copy(CopySpec.Of(canCopy)));
        board.ResolveOn(board.Alice, second, new LayerPart.Copy(CopySpec.Of(GrizzlyBears)));

        var view = board.Compute();

        view[first].Name.Should().Be(Ornithopter.Name);
        view[second].Name.Should().Be(GrizzlyBears.Name);
    }
}
