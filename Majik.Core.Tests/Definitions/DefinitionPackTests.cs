using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Xunit;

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
    public void RefusesMalformedPack(string damage, string path)
    {
        var bytes = Damage(damage);
        var error = Assert.Throws<FormatException>(() => DefinitionPack.Open(bytes));
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Contains("byte ", error.Message, StringComparison.Ordinal);
        Assert.Contains("expected", error.Message, StringComparison.Ordinal);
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
        Assert.Null(pack.Find("\uD800"));

        const string minified = """{"version":1,"classKey":"Key","name":"A \"quoted\" \\ name","definition":{}}""";
        var text = Encoding.UTF8.GetBytes(minified.Insert(minified.IndexOf(':') + 1, " \t\r\n"));
        var single = DefinitionPackWriter.Write([new("Key", "A \"quoted\" \\ name", text)]);
        Assert.Equal(minified, Encoding.UTF8.GetString(single.AsSpan(Word(single, 32))));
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
        using var mapping = MemoryMappedFile.CreateNew(null, bytes.Length);
        using (var writer = mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Write))
            writer.Write(bytes);
        var pack = DefinitionPack.Open(() => mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Read));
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

    private static byte[] Fixture() => DefinitionPackWriter.Write([Card("Ada", "First"), Card("Eve", "Other")]);

    private static DefinitionPackWriter.Input Card(string name, string key) =>
        new(key, name, DefinitionText.Write(key, CardDefinition.Creature(name, "{W}", 1, 2)));

    private static int Word(byte[] bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    private static byte[] Damage(string damage)
    {
        var bytes = Fixture();
        var names = Word(bytes, 20);
        var firstText = Word(bytes, 32);
        switch (damage)
        {
            case "magic": bytes[0] = 0; break;
            case "version": Set(4, 2); break;
            case "count": Set(8, int.MaxValue); break;
            case "negative": Set(36, -1); break;
            case "overlap": Set(52, firstText); break;
            case "offset": Set(32, bytes.Length + 1); break;
            case "order": "Zed"u8.CopyTo(bytes.AsSpan(names)); break;
            case "duplicate": "Eve"u8.CopyTo(bytes.AsSpan(names)); break;
            case "header truncation": return bytes[..12];
            case "index truncation": return bytes[..35];
            case "text truncation": return bytes[..^1];
            case "trailing bytes": return [.. bytes, 0];
            case "UTF-8": bytes[names] = 0xff; break;
            case "wrong card":
                var payload = bytes.AsSpan(firstText);
                "Eve"u8.CopyTo(payload[(payload.IndexOf("\"Ada\""u8) + 1)..]);
                break;
            default: throw new ArgumentException(damage);
        }
        return bytes;

        void Set(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    }
}
