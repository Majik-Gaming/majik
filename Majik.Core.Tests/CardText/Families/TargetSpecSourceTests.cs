using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Targeting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests for the shared target-spec writer")]
public sealed class TargetSpecSourceTests
{
    [Fact]
    public void CompiledSourceReconstructsEveryWritableFilteredEntrySpec()
    {
        var reader = new PutCountersOnTargetFamily();
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var specs = pool.Where(card => PutCountersOnTargetFamily.MayRead(card.OracleText ?? "")
                || card.Faces.Any(face => PutCountersOnTargetFamily.MayRead(face.OracleText ?? "")))
            .SelectMany(card => PrintedLines.Of(card).Select(line => reader.Read(card, line.RecordText)))
            .OfType<LineReading>()
            .Select(read => PutCountersOnTargetFamily.EntersFrame(read)!.Targets[0])
            .Concat(new[] { "target non-Human creature", "target creature or Vehicle you control" }.Select(Read))
            .Distinct()
            .Where(spec => !spec.Description.EndsWith("without flying", StringComparison.Ordinal))
            .ToArray();
        specs.Should().HaveCountGreaterThan(10);
        var sources = specs.Select(TargetSpecSource.TryWrite).ToArray();
        sources.Should().NotContainNulls();
        sources.Should().OnlyContain(source => !source!.Contains('"', StringComparison.Ordinal));

        var tree = CSharpSyntaxTree.ParseText("""
            using Majik.Core.Cards.Types;
            using Majik.Core.CardText.Families;
            using Majik.Core.Targeting;
            public static class Rebuilt
            {
                public static TargetSpec[] Specs() => new TargetSpec[]
                {
            """ + string.Join(",\n", sources) + "} ; }");
        var references = new[] { typeof(object).Assembly.Location, typeof(TargetSpec).Assembly.Location,
            Assembly.Load("System.Runtime").Location }.Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Majik.Core.Tests", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        result.Success.Should().BeTrue(string.Join("\n", result.Diagnostics));
        var restored = (TargetSpec[])Assembly.Load(image.ToArray()).GetType("Rebuilt")!.GetMethod("Specs")!.Invoke(null, null)!;
        restored.Should().Equal(specs);
    }

    [Theory]
    [InlineData("target creature with power 2 or greater")]
    [InlineData("target creature you control without flying")]
    public void AnUnsupportedFilterHasNoSource(string phrase) =>
        TargetSpecSource.TryWrite(Read(phrase)).Should().BeNull();

    private static TargetSpec Read(string phrase) =>
        Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new Phrase(phrase))
        ?? throw new InvalidOperationException($"The target grammar did not read {phrase}.");
}
