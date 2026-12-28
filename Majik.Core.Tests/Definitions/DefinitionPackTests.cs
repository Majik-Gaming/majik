using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Xunit;
using static Majik.Core.Definitions.Storage.DefinitionPackWriter;

namespace Majik.Core.Tests.Definitions;

public sealed class DefinitionPackTests
{
    [Theory]
    [InlineData("magic", "magic")]
    [InlineData("version", "version")]
    [InlineData("count", "count")]
    [InlineData("negative", "text")]
    [InlineData("overlap", "text")]
    [InlineData("offset", "text")]
    [InlineData("order", "order")]
    [InlineData("duplicate", "duplicate")]
    [InlineData("header truncation", "header")]
    [InlineData("index truncation", "index")]
    [InlineData("text truncation", "length")]
    [InlineData("trailing bytes", "length")]
    [InlineData("UTF-8", "UTF-8")]
    [InlineData("valid changed name", "checksum")]
    public void RefusesMalformedPack(string damage, string path)
    {
        var bytes = Damage(damage);
        var error = Assert.Throws<FormatException>(() => DefinitionPack.Open(bytes));
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Contains("byte ", error.Message, StringComparison.Ordinal);
        Assert.Contains("expected", error.Message, StringComparison.Ordinal);

        // The game opens a resource. It refuses the same block at the same place.
        using var mapping = Map(bytes);
        Assert.Equal(error.Message,
            Assert.Throws<FormatException>(() => DefinitionPack.Open(View(mapping, bytes.Length))).Message);
    }

    /// <summary>Each byte of a pack of two cards, changed in turn. The texts need checksums of their own:
    /// one with a 1 that became a 0 still reads.</summary>
    [Fact]
    public void AChangedByteAnywhereIsFoundWhenThePackIsOpenedOrTheCardIsRead()
    {
        var good = Fixture();
        var firstText = Word(good, HeaderSize + 12);
        var secondText = Word(good, HeaderSize + RowSize + 12);
        for (var at = 0; at < good.Length; at++)
        {
            var bytes = good.ToArray();
            bytes[at] ^= 1;
            if (at < firstText)
            {
                Assert.Throws<FormatException>(() => DefinitionPack.Open(bytes));
                continue;
            }
            var pack = DefinitionPack.Open(bytes, "damaged.pack");
            var (broken, whole) = at < secondText ? ("Ada", "Eve") : ("Eve", "Ada");
            var error = Assert.Throws<FormatException>(() => pack.Find(broken));
            Assert.StartsWith(broken, error.Message, StringComparison.Ordinal);
            Assert.Contains("checksum", error.Message, StringComparison.Ordinal);
            Assert.Contains("damaged.pack", error.Message, StringComparison.Ordinal);
            Assert.Equal(whole, pack.Find(whole)!.Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnreadableResourceNamesTheCardAndIsReadOnce(bool closed)
    {
        var bytes = Fixture();
        using var mapping = Map(bytes);
        var opened = 0;
        var pack = DefinitionPack.Open(() =>
        {
            var view = View(mapping, ++opened == 1 || closed ? bytes.Length : bytes.Length - 1)();
            if (opened > 1 && closed)
                view.Dispose();
            return view;
        });
        var error = Assert.Throws<FormatException>(() => pack.Find("Eve"));
        Assert.Contains("Eve: text, byte ", error.Message, StringComparison.Ordinal);
        Assert.Same(error, Assert.Throws<FormatException>(() => pack.Find("Eve")));
        Assert.Equal(2, opened);
    }

    [Fact]
    public void OpensAnEmptyPackAndDoesNotDecodeMissingNames()
    {
        var pack = DefinitionPack.Open(DefinitionPackWriter.Write([]));
        Assert.Equal(0, pack.Count);
        Assert.Empty(pack.Entries());
        Assert.Null(pack.Find("missing"));
    }

    [Fact]
    public void SortsByUtf8AndPreservesEscapesAndSpacesInStrings()
    {
        var cards = new[] { Card("𐀀", "First"), Card("Ａ", "Second"), Card("a", "Third") };
        var bytes = DefinitionPackWriter.Write(cards);
        Assert.Equal(bytes, DefinitionPackWriter.Write(cards.Reverse()));
        var pack = DefinitionPack.Open(bytes);
        Assert.Equal(new[] { ("a", "Third"), ("Ａ", "Second"), ("𐀀", "First") }, pack.Entries());
        foreach (var card in cards)
            Assert.Equal(card.Name, pack.Find(card.Name)!.Name);
        Assert.Null(pack.Find("A"));
        Assert.Null(pack.Find("Ａa"));
        // A lone surrogate is in no name, wherever it stands and whatever half it is.
        foreach (var alone in new[] { "\uD800", "\uDC00", "a\uD800", "\uD800a", "\uFF21\uDC00", "\uD800\uD800\uDC00" })
            Assert.Null(pack.Find(alone));

        const string minified = """{"version":1,"classKey":"Key","name":"A \"quoted\" \\ name","definition":{}}""";
        var text = Encoding.UTF8.GetBytes(minified.Insert(minified.IndexOf(':') + 1, " \t\r\n"));
        var single = DefinitionPackWriter.Write([new("Key", "A \"quoted\" \\ name", text)]);
        Assert.Equal(minified, Encoding.UTF8.GetString(single.AsSpan(Word(single, HeaderSize + 12))));
    }

    [Theory]
    [InlineData("Beta", "Other", "name", "Beta")]
    [InlineData("Alpha", "other", "classKey", "other")]
    [InlineData("Beta", "Elsewhere", "classKey", "Elsewhere")]
    [InlineData("", "Other", "name", "empty")]
    public void WriterRefusesMismatchedIdentity(string name, string key, string path, string value)
    {
        var original = Card("Alpha", "Other");
        var error = Assert.Throws<FormatException>(() => DefinitionPackWriter.Write([new(key, name, original.Text)]));
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Contains(value, error.Message, StringComparison.Ordinal);
        Assert.Contains("Alpha", error.Message, StringComparison.Ordinal);
        Assert.Contains("Other", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Alpha", "Elsewhere")]
    [InlineData("Beta", "other")]
    public void WriterRefusesDuplicateIdentities(string name, string key)
    {
        var error = Assert.Throws<FormatException>(() =>
            DefinitionPackWriter.Write([Card("Alpha", "Other"), Card(name, key)]));
        foreach (var value in new[] { "Alpha", "Other", name, key })
            Assert.Contains(value, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PublishesEachColdDefinitionOrFailureOnceAcross32Threads(bool fail, bool twoNames)
    {
        var bytes = fail ? Damage("wrong card") : Fixture();
        using var mapping = Map(bytes);
        var opened = 0;
        var pack = DefinitionPack.Open(() =>
        {
            Interlocked.Increment(ref opened);
            return View(mapping, bytes.Length)();
        });
        using var gate = new Barrier(32);
        var readers = Enumerable.Range(0, 32).Select(i => Task.Factory.StartNew(() =>
        {
            gate.SignalAndWait();
            if (!twoNames)
                return (Ada: Read("Ada"), Eve: (object?)null);
            var first = i % 2 == 0 ? "Ada" : "Eve";
            var second = first == "Ada" ? "Eve" : "Ada";
            var a = Read(first);
            var b = Read(second);
            return first == "Ada" ? (Ada: a, Eve: b) : (Ada: b, Eve: a);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var results = await Task.WhenAll(readers);
        Assert.All(results, result =>
        {
            Assert.Same(results[0].Ada, result.Ada);
            Assert.Same(results[0].Eve, result.Eve);
        });
        if (fail)
        {
            var error = Assert.IsType<FormatException>(results[0].Ada);
            Assert.Contains("Ada: name, byte ", error.Message, StringComparison.Ordinal);
            Assert.Same(error, Read("Ada"));
        }
        else
            Assert.Equal("Ada", Assert.IsType<CardDefinition>(results[0].Ada).Name);
        if (twoNames)
            Assert.Equal("Eve", Assert.IsType<CardDefinition>(results[0].Eve).Name);
        Assert.Null(pack.Find("No such card"));
        // One view for the index and one for each card, also for the card that failed and was asked for again.
        Assert.Equal(twoNames ? 3 : 2, opened);

        object Read(string name) => fail && name == "Ada"
            ? Assert.Throws<FormatException>(() => pack.Find(name))
            : pack.Find(name)!;
    }

    [Fact]
    public void WarmLookupAllocatesNothing()
    {
        var pack = DefinitionPack.Open(Fixture());
        var first = pack.Find("Ada");
        var before = GC.GetAllocatedBytesForCurrentThread();
        var same = true;
        for (var i = 0; i < 10_000; ++i)
            same &= ReferenceEquals(first, pack.Find("Ada"));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.NotNull(first);
        Assert.True(same);
        Assert.Equal(0, allocated);
    }

    private static MemoryMappedFile Map(byte[] bytes)
    {
        var mapping = MemoryMappedFile.CreateNew(null, bytes.Length);
        using var writer = mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Write);
        writer.Write(bytes);
        return mapping;
    }

    private static Func<UnmanagedMemoryStream> View(MemoryMappedFile mapping, int length) =>
        () => mapping.CreateViewStream(0, length, MemoryMappedFileAccess.Read);

    private static byte[] Fixture() => DefinitionPackWriter.Write([Card("Ada", "First"), Card("Eve", "Other")]);

    private static DefinitionPackWriter.Input Card(string name, string key) =>
        new(key, name, DefinitionText.Write(key, CardDefinition.Creature(name, "{W}", 1, 2)));

    private static int Word(byte[] bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    private static byte[] Damage(string damage)
    {
        var bytes = Fixture();
        var names = Word(bytes, HeaderSize);
        var firstText = Word(bytes, HeaderSize + 12);
        switch (damage)
        {
            case "magic": bytes[0] = 0; break;
            case "version": Set(4, FormatVersion + 1); break;
            case "count": Set(8, int.MaxValue); break;
            case "negative": Set(HeaderSize + 16, -1); break;
            case "overlap": Set(HeaderSize + RowSize + 12, firstText); break;
            case "offset": Set(HeaderSize + 12, bytes.Length + 1); break;
            case "order": "Zed"u8.CopyTo(bytes.AsSpan(names)); break;
            case "duplicate": "Eve"u8.CopyTo(bytes.AsSpan(names)); break;
            case "header truncation": return bytes[..12];
            case "index truncation": return bytes[..(HeaderSize + 15)];
            case "text truncation": return bytes[..^1];
            case "trailing bytes": return [.. bytes, 0];
            case "valid changed name": bytes[names + 2] = (byte)'c'; break;
            case "UTF-8": bytes[names] = 0xff; break;
            case "wrong card":
                var payload = bytes.AsSpan(firstText);
                "Eve"u8.CopyTo(payload[(payload.IndexOf("\"Ada\""u8) + 1)..]);
                ComputeTextChecksum(payload[..Word(bytes, HeaderSize + 16)],
                    bytes.AsSpan(HeaderSize + TextChecksumOffset, TextChecksumSize));
                break;
            default: throw new ArgumentException(damage);
        }
        if (damage != "valid changed name")
            ComputeIndexChecksum(bytes.AsSpan(0, firstText), bytes.AsSpan(ChecksumOffset, ChecksumSize));
        return bytes;

        void Set(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    }
}
