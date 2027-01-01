using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Random;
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

    // CR 613.7, 613.8. The same random board twice. In the second one the witness copies a creature
    // with a static ability of the copy layer, so the engine has to ask every copy about every other.
    [Fact]
    public void TheShortWayGivesEveryObjectWhatTheDependencySearchGivesIt()
    {
        for (var seed = 1; seed <= 300; seed++)
        {
            var (quick, objects, effects) = RandomBoard(seed, GrizzlyBears);
            var (full, same, _) = RandomBoard(seed, GrizzlyBears.WithAbilities(
                Static(Selector.Source, new LayerPart.Copy(CopySpec.Of(GrizzlyBears)))));

            var asked = LayerEngine.Compute(full.State, InRandomOrder(full.Effects, seed), out var long_);
            var given = LayerEngine.Compute(quick.State, InRandomOrder(quick.Effects, seed), out var short_);

            long_.Pairs.Should().BeGreaterThanOrEqualTo(short_.Pairs + effects * (effects - 1) / 2, "seed {0}", seed);
            same.Should().Equal(objects);
            foreach (var obj in objects)
                Describe(given[obj]).Should().Be(Describe(asked[obj]), "seed {0}", seed);
        }
    }

    private static (LayerBoard Board, IReadOnlyList<ObjectRef> Objects, int Copies) RandomBoard(
        int seed, ObjectCharacteristics witnessCopies)
    {
        var random = new GameRandom(seed);
        ObjectCharacteristics[] cards =
        [
            GrizzlyBears, Ornithopter, LordOfAtlantis, FloodpitsDrowner, DressDown, AnthemOfChampions, GarruksUprising,
            EmpyreanEagle, Tarmogoyf, BloodMoon, HarbingerOfTheSeas, Urborg, DryadOfTheIlysianGrove,
            Basic(CardSubtype.Forest), Land("Wastes"),
        ];
        var board = new LayerBoard();
        var witness = board.Add(board.Alice, GrizzlyBears);
        var objects = new List<ObjectRef>();
        for (var i = 0; i < 8; i++)
        {
            var obj = board.Add(random.Next(2) == 0 ? board.Alice : board.Bob, cards[random.Next(cards.Length)]);
            if (random.Next(5) == 0) board.Change(obj, o => o with { FaceDown = true });
            objects.Add(obj);
        }
        var copies = 1;
        for (var i = 0; i < 12; i++)
        {
            var obj = objects[random.Next(objects.Count)];
            switch (random.Next(8))
            {
                case 0: board.ResolveOn(board.Alice, obj, new LayerPart.Control(PlayerSelector.You)); break;
                case 1: board.ResolveOn(board.Alice, obj, IsAlso(CardType.Creature), BaseIs(4, 4)); break;
                case 2: board.ResolveOn(board.Bob, obj, LosesAllAbilities); break;
                case 3:
                    // One copy for several objects: each other creature becomes it.
                    board.Resolve(board.Bob, obj, [.. objects.Where(o => o != obj)],
                        new LayerPart.Copy(CopySpec.Of(cards[random.Next(cards.Length)])));
                    copies++;
                    break;
                default:
                    board.ResolveOn(board.Bob, obj, new LayerPart.Copy(CopySpec.Of(cards[random.Next(cards.Length)])));
                    copies++;
                    break;
            }
        }
        // The latest copy, so that every other one is applied beside it.
        board.ResolveOn(board.Alice, witness, new LayerPart.Copy(CopySpec.Of(witnessCopies)));
        return (board, objects, copies);
    }

    private static ActiveEffect[] InRandomOrder(IReadOnlyList<ActiveEffect> effects, int seed)
    {
        var order = effects.ToList();
        new GameRandom(seed).Shuffle(order);
        return [.. order];
    }

    private static string Describe(ObjectCharacteristics row) => string.Join(" | ",
        row.Name, row.Controller, row.Power, row.Toughness,
        string.Join(",", row.Types.Order()), string.Join(",", row.Supertypes.Order()), string.Join(",", row.Colors.Order()),
        string.Join(",", row.Subtypes.Select(s => s.ToString()).Order(StringComparer.Ordinal)),
        string.Join(",", row.Abilities.Select(a => $"{a.Def} {a.Since}")));
}
