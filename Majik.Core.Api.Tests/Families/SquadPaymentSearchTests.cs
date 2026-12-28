using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SquadPaymentSearchTests(ITestOutputHelper output)
{
    [Fact]
    public void SmallMixedBoardsAgreeWithExhaustivePayments()
    {
        var random = new System.Random(702157);
        for (var sample = 0; sample < 60; sample++)
        {
            using var game = new TestGame();
            var sources = Enumerable.Range(0, random.Next(1, 9))
                .Select(_ => random.Next(3)).ToArray();
            foreach (var source in sources)
                game.Place(game.Alice, source switch { 0 => "Plains", 1 => "Island", _ => "Adarkar Wastes" });
            var floating = random.Next(3);
            if (floating > 0) game.AddMana(game.Alice, new string('W', floating));
            var (spell, trial, instance) = Position(game);
            var expected = 0;
            for (var count = 0; count <= sources.Length + floating; count++)
            {
                if (Exhaustive(0, floating, 0, count)) expected = count;
                Assert.Equal(Exhaustive(0, floating, 0, count), CanPay(spell, trial, instance, count));
            }
            Assert.Equal(expected, AnnounceSquad.Maximum(count => CanPay(spell, trial, instance, count), 30));

            // Independent oracle: the source can be left unused or tapped once for an offered color.
            bool Exhaustive(int index, int white, int blue, int count)
            {
                if (white >= 1 + count && blue >= 1 && white + blue >= 2 + 2 * count) return true;
                if (index == sources.Length) return false;
                return Exhaustive(index + 1, white, blue, count)
                    || (sources[index] != 1 && Exhaustive(index + 1, white + 1, blue, count))
                    || (sources[index] != 0 && Exhaustive(index + 1, white, blue + 1, count));
            }
        }
    }

    /// <summary>Creatures that make mana, sources that sacrifice a creature or themselves and an Elf that counts
    /// Elves, against every order of activations.</summary>
    [Fact]
    public void BoardsWithSacrificesAndCountedManaAgreeWithEveryOrderOfActivations()
    {
        string[] names = ["Forest", "Plains", "Llanowar Elves", "Grizzly Bears", "Treasure", "Phyrexian Altar", "Elvish Archdruid", "Sol Ring"];
        var random = new System.Random(601);
        var largest = 0;
        for (var sample = 0; sample < 80; sample++)
        {
            using var game = new TestGame();
            var board = Enumerable.Range(0, random.Next(2, 7)).Select(_ => random.Next(names.Length)).ToArray();
            // One of each engine keeps the oracle small.
            board = [.. board.Where((kind, index) => kind is < 5 or 7 || Array.IndexOf(board, kind) == index)];
            foreach (var kind in board)
            {
                if (names[kind] == "Treasure")
                    game.Place(game.Alice, (Majik.Core.Cards.Card)Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice), ZoneType.Battlefield);
                else game.Place(game.Alice, names[kind]);
            }
            Assert.All(game.Alice.Zones.Battlefield.CardsView,
                source => Assert.True(Majik.Core.CardData.CardImplementation.IsPlayable(source, out var why), why));
            var (_, trial, _) = Position(game);
            var price = ManaCost.Parse(random.Next(2) == 0 ? "{1}{G}" : "{2}");
            var green = price.Green;
            var card = game.Place(game.Alice, new Majik.Core.Cards.Creature("Search fixture", "{W}", 1, 1), ZoneType.Hand);
            var spell = new CastProposal
            {
                Card = card, Caster = game.Alice, Definition = new SpellDefinition([], false, [], static _ => []),
            };
            var squad = new SquadInstance(card.Name, 0, price);
            var pools = Pools(board, names);
            bool Expected(int count) => pools.Any(pool =>
                pool.White >= 1 && pool.Green >= green * count && pool.White + pool.Green + pool.Other >= 1 + 2 * count);

            for (var count = 0; count <= 12; count++)
                Assert.True(Expected(count) == CanPay(spell, trial, squad, count),
                    $"{string.Join(", ", board.Select(kind => names[kind]))}: {count} times {price.ToBraceString()}");
            var maximum = Enumerable.Range(0, 40).LastOrDefault(Expected);
            Assert.Equal(maximum, AnnounceSquad.Maximum(count => CanPay(spell, trial, squad, count), 1000));
            largest = Math.Max(largest, maximum);
        }
        Assert.True(largest >= 3, $"The boards are too poor to tell: {largest}.");
    }

    // Independent oracle: every pool some order of activations can reach. Other is mana that is neither white nor green.
    private static HashSet<(int White, int Green, int Other)> Pools(int[] board, string[] names)
    {
        var pools = new HashSet<(int, int, int)>();
        var seen = new HashSet<(int, int, int, int, int)>();
        Visit(0, 0, 0, 0, 0);
        return pools;

        void Visit(int tapped, int gone, int white, int green, int other)
        {
            if (!seen.Add((tapped, gone, white, green, other))) return;
            pools.Add((white, green, other));
            for (var i = 0; i < board.Length; i++)
            {
                if ((gone >> i & 1) != 0) continue;
                var tap = tapped | 1 << i;
                var ready = (tapped >> i & 1) == 0;
                switch (names[board[i]])
                {
                    case "Forest" or "Llanowar Elves" when ready: Visit(tap, gone, white, green + 1, other); break;
                    case "Plains" when ready: Visit(tap, gone, white + 1, green, other); break;
                    case "Sol Ring" when ready: Visit(tap, gone, white, green, other + 2); break;
                    case "Elvish Archdruid" when ready: Visit(tap, gone, white, green + Elves(gone), other); break;
                    case "Treasure" when ready:
                        Visit(tap, gone | 1 << i, white + 1, green, other);
                        Visit(tap, gone | 1 << i, white, green + 1, other);
                        break;
                    case "Phyrexian Altar":
                        foreach (var victim in Creatures(gone))
                        {
                            Visit(tapped, gone | 1 << victim, white + 1, green, other);
                            Visit(tapped, gone | 1 << victim, white, green + 1, other);
                        }
                        break;
                }
            }
        }

        int Elves(int gone) => Creatures(gone).Count(i => names[board[i]] != "Grizzly Bears");

        IEnumerable<int> Creatures(int gone) => Enumerable.Range(0, board.Length)
            .Where(i => (gone >> i & 1) == 0 && names[board[i]] is "Llanowar Elves" or "Grizzly Bears" or "Elvish Archdruid");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(100)]
    public void ALongRowOfSourcesKeepsWorkBounded(int sources)
    {
        using var game = new TestGame();
        for (var i = 0; i < sources; i++) game.Place(game.Alice, i % 2 == 0 ? "Plains" : "Island");
        var (spell, trial, instance) = Position(game);
        bool Can(int count) => CanPay(spell, trial, instance, count);
        _ = AnnounceSquad.Maximum(Can, 1000);
        var checkedCounts = new HashSet<int>();
        var maximum = 0;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            maximum = AnnounceSquad.Maximum(count =>
            {
                Assert.True(checkedCounts.Add(count));
                return Can(count);
            }, 1000);
        }, beforeEachPass: () =>
        {
            checkedCounts = [];
            ManaPaymentResolver.ResetSearchStates();
        }).AtMost(sources * 20_000L);
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"{sources} sources: {checkedCounts.Count} checks, {states} search states, {bytes} allocated bytes");
        Assert.Equal(sources / 2 - 1, maximum);
        Assert.InRange(checkedCounts.Count, 1, 16);
        Assert.InRange(states, 1, sources * 16);
        Assert.True(bytes > 0);
    }

    private static (CastProposal Spell, CastDryContext Trial, SquadInstance Squad) Position(TestGame game)
    {
        var card = game.Place(game.Alice, new Majik.Core.Cards.Creature("Search fixture", "{W}{U}", 1, 1), ZoneType.Hand);
        var trial = new CastDryContext(game.Context(game.Alice), new ManaAvailability(PaymentContext.For(game.Alice)), null);
        var proposal = new CastProposal
        {
            Card = card, Caster = game.Alice,
            Definition = new SpellDefinition([], false, [], static _ => []),
        };
        return (proposal, trial, new SquadInstance(card.Name, 0, ManaCost.Parse("{1}{W}")));
    }

    private static bool CanPay(CastProposal spell, CastDryContext trial, SquadInstance squad, int count) =>
        ActivateManaAbilities.CanPayOption(spell with
        {
            Additional = spell.Additional.Add(new SquadAdditionalCost(new SquadPayment(squad, count))),
        }, trial);
}
