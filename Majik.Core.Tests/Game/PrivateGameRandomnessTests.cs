using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Game;

[Trait("Category", "Guard")]
public sealed class PrivateGameRandomnessTests
{
    private const string VectorTable = "Majik.Core.Tests/Game/private-randomness-v2.tsv";
    private const uint VectorSeat = 0x01020304;

    [Fact]
    public void MatchesIndependentVectorsForAllPurposesAndAcrossBlocks()
    {
        var rows = Ratchet.Rows(Ratchet.Working.Read(VectorTable)).ToDictionary(row => row[0]);
        var sources = PrivateGameRandomness.FromRoot(VectorRoot());

        foreach (var purpose in Enum.GetValues<RandomPurpose>())
        {
            var row = rows[purpose.ToString()];
            uint? seat = row[1] == "-" ? null : uint.Parse(row[1], CultureInfo.InvariantCulture);
            var expected = row[2].Split(',');
            if (purpose is RandomPurpose.Ids or RandomPurpose.CopyIds)
            {
                var ids = purpose is RandomPurpose.Ids ? sources.GetIds() : sources.NewCopyIds();
                Assert.Equal(expected.Select(Guid.Parse), expected.Select(_ => ids.NextId()));
            }
            else
            {
                var stream = sources.GetStream(purpose, seat);
                Assert.Equal(expected.Select(value => int.Parse(value, CultureInfo.InvariantCulture)),
                    expected.Select(_ => stream.Next(int.MinValue, int.MaxValue)));
            }
        }

        // This width rejects nearly half the words before a result. The fixed input
        // rejects at the end of a block as well as within one.
        var start = PrivateGameRandomness.FromRoot(VectorRoot()).GetStream(RandomPurpose.Start);
        Assert.Equal(rows["Rejection"][2].Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)),
            Enumerable.Range(0, 12).Select(_ => start.Next(-1073741824, 1073741825)));
    }

    [Fact]
    public void NextKeepsHalfOpenBoundsAndDieUsesTheFullPositiveIntRange()
    {
        var stream = PrivateGameRandomness.FromRoot(VectorRoot()).GetStream(RandomPurpose.Public);
        var control = PrivateGameRandomness.FromRoot(VectorRoot()).GetStream(RandomPurpose.Public);
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Next(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Next(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.RollDie(0));
        Assert.Equal(0, stream.Next(0));
        Assert.Equal(0, stream.Next(1));
        Assert.Equal(int.MaxValue, stream.Next(int.MaxValue, int.MaxValue));
        Assert.Equal(int.MinValue, stream.Next(int.MinValue, int.MinValue + 1));
        Assert.Equal(1, stream.RollDie(1));
        Assert.Equal(control.Next(2) == 0, stream.FlipCoin());
        Assert.Equal(control.Next(int.MaxValue) + 1, stream.RollDie(int.MaxValue));
        Assert.Equal(control.Next(1 << 30), stream.Next(1 << 30));
        Assert.Equal(control.Next(int.MinValue, int.MaxValue), stream.Next(int.MinValue, int.MaxValue));
    }

    [Fact]
    public void CountersRefuseWrapAndARejectedCallCannotResetThem()
    {
        var sources = PrivateGameRandomness.FromRoot(VectorRoot());
        var ids = sources.GetIds();
        PrivateField(ids, "_counter").SetValue(ids, ulong.MaxValue - 1);
        var rows = Ratchet.Rows(Ratchet.Working.Read(VectorTable)).ToDictionary(row => row[0]);
        Assert.Equal(Guid.Parse(rows["LastId"][2]), ids.NextId());
        Assert.Throws<OverflowException>(() => ids.NextId());
        Assert.Throws<OverflowException>(() => ids.NextId());

        var stream = sources.GetStream(RandomPurpose.Start);
        PrivateField(stream, "_nextBlock").SetValue(stream, ulong.MaxValue - 1);
        foreach (string word in rows["LastBlock"][2].Split(','))
            Assert.Equal(int.Parse(word, CultureInfo.InvariantCulture), stream.Next(int.MinValue, int.MaxValue));
        Assert.Throws<OverflowException>(() => stream.Next(2));
        Assert.Throws<OverflowException>(() => stream.Next(2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void StreamsKeepTheirOwnCursorsAndKeysIncludingStartAndOpening(int seats)
    {
        var control = PrivateGameRandomness.FromRoot(VectorRoot());
        var sources = PrivateGameRandomness.FromRoot(VectorRoot());
        var start = sources.GetStream(RandomPurpose.Start);
        var untouchedStart = control.GetStream(RandomPurpose.Start);
        var opening = sources.GetStream(RandomPurpose.Opening, 0);
        for (int i = 0; i < 100; i++)
            _ = opening.Next(int.MaxValue);
        Assert.Same(opening, sources.GetStream(RandomPurpose.Opening, 0));

        Assert.Equal(ShuffleDeck(control.GetStream(RandomPurpose.Opening, 1)),
            ShuffleDeck(sources.GetStream(RandomPurpose.Opening, 1)));
        var changedOpening = PrivateGameRandomness.FromRoot(new byte[32]).GetStream(RandomPurpose.Opening, 0);
        Assert.False(ShuffleDeck(control.GetStream(RandomPurpose.Opening, 0)).SequenceEqual(ShuffleDeck(changedOpening)));

        var copy = sources.NewCopyIds();
        var untouchedCopy = control.NewCopyIds();
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(untouchedStart.Next(seats), start.Next(seats));
            foreach (var purpose in new[] { RandomPurpose.Shuffle, RandomPurpose.Order, RandomPurpose.Choice, RandomPurpose.Bot })
                Assert.Equal(control.GetStream(purpose, 0).Next(60), sources.GetStream(purpose, 0).Next(60));
            foreach (var purpose in new[] { RandomPurpose.Seating, RandomPurpose.Public, RandomPurpose.Deck })
                Assert.Equal(control.GetStream(purpose).Next(60), sources.GetStream(purpose).Next(60));
            Assert.Equal(control.GetIds().NextId(), sources.GetIds().NextId());
            Assert.Equal(untouchedCopy.NextId(), copy.NextId());
        }
    }

    [Fact]
    public void EachCopyCountsItsOwnIdsAndAdvancesNoOther()
    {
        var control = PrivateGameRandomness.FromRoot(VectorRoot());
        var sources = PrivateGameRandomness.FromRoot(VectorRoot());
        var first = sources.NewCopyIds();
        var firstIds = Enumerable.Range(0, 3).Select(_ => first.NextId()).ToArray();
        var second = sources.NewCopyIds();
        Assert.Equal(firstIds, Enumerable.Range(0, 3).Select(_ => second.NextId()));

        var live = Enumerable.Range(0, 3).Select(_ => sources.GetIds().NextId()).ToArray();
        Assert.Equal(Enumerable.Range(0, 3).Select(_ => control.GetIds().NextId()), live);
        Assert.Empty(live.Intersect(firstIds));
    }

    [Fact]
    public void EveryRootIsDrawnWholeFromThePlatformGenerator()
    {
        // A fixed root, or a short seed padded to 32 bytes, leaves a bit that never changes.
        var everSet = new byte[32];
        var alwaysSet = Enumerable.Repeat((byte)0xff, 32).ToArray();
        for (int game = 0; game < 128; game++)
        {
            var sources = PrivateGameRandomness.Create();
            var root = (byte[])PrivateField(sources, "_root").GetValue(sources)!;
            Assert.Equal(32, root.Length);
            for (int i = 0; i < root.Length; i++)
            {
                everSet[i] |= root[i];
                alwaysSet[i] &= root[i];
            }
        }
        Assert.All(everSet, bits => Assert.Equal(0xff, bits));
        Assert.All(alwaysSet, bits => Assert.Equal(0, bits));

        // What the bytes look like cannot tell a weak generator from the platform's.
        var create = typeof(PrivateGameRandomness).GetMethod(
            nameof(PrivateGameRandomness.Create), BindingFlags.Static | BindingFlags.NonPublic)!;
        var called = CompiledCode.Instructions(create)
            .Where(instruction => instruction.Op.FlowControl == System.Reflection.Emit.FlowControl.Call)
            .Select(instruction => create.Module.ResolveMethod(instruction.Token)!)
            .Select(method => (method.DeclaringType, method.Name));
        Assert.Equal([(typeof(RandomNumberGenerator), nameof(RandomNumberGenerator.GetBytes)),
            (typeof(PrivateGameRandomness), ".ctor")], called);
    }

    [Fact]
    public void DrawsAndIdsAllocateNothingAfterSetup()
    {
        var sources = PrivateGameRandomness.FromRoot(VectorRoot());
        var stream = sources.GetStream(RandomPurpose.Public);
        var ids = sources.GetIds();
        for (int i = 0; i < 100; i++)
        {
            _ = stream.Next(60);
            _ = ids.NextId();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            _ = stream.Next(60);
            _ = ids.NextId();
        }
        var after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(before, after);
    }

    [Fact]
    public void FirstDrawsAcrossPurposesAndSeatsAndTheStarterAndOpeningHaveNoPairedBias()
    {
        var counts = new int[12, 12, 4];
        var starterAndBottom = new int[4];
        Span<byte> root = stackalloc byte[32];
        Span<byte> idBytes = stackalloc byte[16];
        root.Clear();
        for (int seed = 1; seed <= 1000; seed++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(root, seed);
            var sources = PrivateGameRandomness.FromRoot(root);
            sources.GetIds().NextId().TryWriteBytes(idBytes);
            var start = sources.GetStream(RandomPurpose.Start);
            var opening = sources.GetStream(RandomPurpose.Opening, 0);
            int[] bits =
            [
                start.Next(2), opening.Next(2), sources.GetStream(RandomPurpose.Opening, 1).Next(2),
                sources.GetStream(RandomPurpose.Seating).Next(2), sources.GetStream(RandomPurpose.Shuffle, 0).Next(2),
                sources.GetStream(RandomPurpose.Order, 0).Next(2), sources.GetStream(RandomPurpose.Choice, 0).Next(2),
                sources.GetStream(RandomPurpose.Public).Next(2), sources.GetStream(RandomPurpose.Bot, 0).Next(2),
                sources.GetStream(RandomPurpose.Deck).Next(2), idBytes[0] & 1,
                sources.NewCopyIds().NextId().ToByteArray()[0] & 1,
            ];
            for (int left = 0; left < bits.Length; left++)
                for (int right = left + 1; right < bits.Length; right++)
                    counts[left, right, bits[left] * 2 + bits[right]]++;
            var freshOpening = PrivateGameRandomness.FromRoot(root).GetStream(RandomPurpose.Opening, 0);
            starterAndBottom[bits[0] * 2 + Array.IndexOf(ShuffleDeck(freshOpening), 0) / 30]++;
        }

        for (int left = 0; left < counts.GetLength(0); left++)
            for (int right = left + 1; right < counts.GetLength(1); right++)
                for (int cell = 0; cell < counts.GetLength(2); cell++)
                    Assert.InRange(counts[left, right, cell], 190, 310);

        Assert.All(starterAndBottom, count => Assert.InRange(count, 190, 310));
    }

    [Fact]
    public void EntropyFactoryAndFixedRootKeepOnlyPrivateState()
    {
        var root = VectorRoot();
        var sources = PrivateGameRandomness.FromRoot(root);
        root.AsSpan().Clear();
        var stream = sources.GetStream(RandomPurpose.Opening, VectorSeat);
        var ids = sources.GetIds();
        Assert.Same(ids, sources.GetIds());
        var control = PrivateGameRandomness.FromRoot(VectorRoot());
        Assert.Equal(control.GetStream(RandomPurpose.Opening, VectorSeat).Next(60), stream.Next(60));
        Assert.Equal(control.GetIds().NextId(), ids.NextId());

        foreach (object source in new object[] { sources, stream, ids })
        {
            var type = source.GetType();
            Assert.Empty(type.GetProperties());
            Assert.Equal("{}", JsonSerializer.Serialize(source));
            Assert.Equal(type.Name, $"{source}");
            Assert.Equal(type.Name, type.GetCustomAttribute<DebuggerDisplayAttribute>()!.Value);
            Assert.All(type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance),
                field => Assert.Equal(DebuggerBrowsableState.Never,
                    field.GetCustomAttribute<DebuggerBrowsableAttribute>()!.State));
        }

        var failures = new Exception[]
        {
            Assert.Throws<ArgumentException>(() => PrivateGameRandomness.FromRoot(VectorRoot()[..31])),
            Assert.Throws<ArgumentException>(() => sources.GetStream(RandomPurpose.Opening)),
            Assert.Throws<ArgumentException>(() => sources.GetStream(RandomPurpose.Start, 0)),
            Assert.Throws<ArgumentOutOfRangeException>(() => sources.GetStream((RandomPurpose)99)),
            Assert.Throws<ArgumentOutOfRangeException>(() => stream.Next(-1)),
        };
        byte[][] secrets = [VectorRoot(), (byte[])PrivateField(stream, "_key").GetValue(stream)!,
            (byte[])PrivateField(ids, "_key").GetValue(ids)!];
        Assert.All(failures, failure =>
        {
            Assert.Empty(failure.Data);
            var diagnostic = failure.ToString();
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(Convert.ToHexString(secret), diagnostic, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Convert.ToBase64String(secret), diagnostic, StringComparison.Ordinal);
            }
        });
    }

    private static byte[] VectorRoot() => Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();

    private static int[] ShuffleDeck(KeyedGameRandom stream)
    {
        var deck = Enumerable.Range(0, 60).ToArray();
        stream.Shuffle(deck);
        return deck;
    }

    private static FieldInfo PrivateField(object source, string name) =>
        source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
