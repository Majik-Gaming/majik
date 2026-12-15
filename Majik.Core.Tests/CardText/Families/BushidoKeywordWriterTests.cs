using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of a numbered keyword, <c>WithKeyword("Bushido", n)</c> (CR 702.45a, 702.45b): the number is the
/// instance's own, and each instance is written.</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class BushidoKeywordWriterTests : IDisposable
{
    private readonly GeneratedFolder _generated = new();

    public void Dispose() => _generated.Dispose();

    private (int Exit, string Output) Run(params string[] args) => _generated.Run(args);

    private string Read(string file) => _generated.Read(file);

    [Theory]
    [InlineData("Bushido", 2)]
    [InlineData("Soulshift", 0)]
    public void NumberedTriggers_ShareTheSourceWriter(string name, int value)
    {
        var card = Written(Row("Fixture Keyword Bearer"));
        var definition = CardDefinition.Creature(card.Card, "{1}", 2, 2)
            .WithAbility(new AbilityDef.Keyword(name) { Value = value })
            .Build();
        DefinitionSource.Write(card with { Definition = definition }).Should().Contain($".WithKeyword(\"{name}\", {value})");
    }

    [Theory]
    [InlineData("Flying", 1)]
    [InlineData("Prowess", 1)]
    [InlineData("Bushido", -1)]
    public void TheWriterRefusesUnsupportedValuedKeywords(string name, int value)
    {
        var card = Written(Row("Fixture Keyword Bearer"));
        var definition = CardDefinition.Creature(card.Card, "{1}", 2, 2)
            .WithAbility(new AbilityDef.Keyword(name) { Value = value })
            .Build();
        Assert.Throws<NotSupportedException>(() => DefinitionSource.Write(card with { Definition = definition }));
    }

    [Theory]
    [InlineData("Devoted Retainer", "DevotedRetainer.cs", 1)]
    [InlineData("Jade Avenger", "JadeAvenger.cs", 2)]
    public void ABushidoCard_WritesItsNumberAndTheSameBytesOnASecondRun(string card, string file, int value)
    {
        var first = Run("--card", card);
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("1 written");
        var path = Path.Combine(_generated.Path, file);
        var bytes = File.ReadAllBytes(path);
        Read(file).Should().Contain($".WithKeyword(\"Bushido\", {value})").And.NotContain($"Bushido {value}");

        var again = Run("--card", card);
        again.Exit.Should().Be(0, again.Output);
        again.Output.Should().Contain("1 unchanged");
        File.ReadAllBytes(path).Should().Equal(bytes);
    }

    [Fact]
    public void TwoInstances_AreBothWritten_InPrintedOrder()
    {
        var text = DefinitionSource.Write(Hand(new AbilityDef.Keyword("Bushido") { Value = 1 }, new AbilityDef.Keyword("Bushido") { Value = 2 }));

        text.Should().Contain(".WithKeyword(\"Bushido\", 1)\n        .WithKeyword(\"Bushido\", 2);\n");
    }
}
