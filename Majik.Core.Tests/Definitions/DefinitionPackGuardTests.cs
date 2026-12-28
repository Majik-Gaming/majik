using System.Security.Cryptography;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Tests.CardText;
using Xunit.Abstractions;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Majik.Core.Counters;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class DefinitionPackGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryGeneratedDeclarationRoundTripsThroughOnePack()
    {
        var declarations = GeneratedCardInventory.Entries.OrderBy(row => row.Name, StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(declarations);
        var repository = EmbeddedCardRepository.Shared;
        var inputs = new List<DefinitionPackWriter.Input>(declarations.Length);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in declarations)
        {
            var (name, key, declaration) = (entry.Name, entry.ClassKey, entry.Declaration);
            var row = repository.GetByName(name);
            Assert.Equal(name, row?.Name);
            var result = DefinitionGenerator.Generate(row!);
            Assert.True(result.Card is not null, $"{name}: {string.Join("; ", result.Refusals)}");
            var fresh = result.Card!;
            Assert.Equal(key, fresh.ClassName);
            Assert.True(declaration.Equals(fresh.Definition), $"{name}: the packed and fresh declarations differ");
            var text = DefinitionOutput.Bytes(fresh, DefinitionForm.Data);
            Assert.True(text.AsSpan().SequenceEqual(DefinitionText.Write(key, declaration)), $"{name}: the canonical dumps differ");
            var checkedIn = File.ReadAllBytes(Path.Combine(GeneratedDefinitionTestFiles.Folder,
                GeneratedDefinitionTestFiles.FileName(key)));
            Assert.True(text.AsSpan().SequenceEqual(checkedIn), $"{name}: the committed text differs from the generated text");
            digest.AppendData(text);
            inputs.Add(new(key, name, text));
        }
        Assert.Equal(declarations.Length, Directory.GetFiles(GeneratedDefinitionTestFiles.Folder, "*.def.json").Length);
        var bytes = DefinitionPackWriter.Write(inputs);
        Assert.True(bytes.AsSpan().SequenceEqual(DefinitionPackWriter.Write(inputs.AsEnumerable().Reverse())),
            "pack bytes must be independent of the file iteration order");
        // Through a resource's view, the way of the game: each text is copied out of the block by its own offset.
        using var mapping = MemoryMappedFile.CreateNew(null, bytes.Length);
        using (var writer = mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Write))
            writer.Write(bytes);
        var pack = DefinitionPack.Open(() => mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Read));
        Assert.Equal(declarations.Length, pack.Count);
        var seat = GameBuilder.BuildTemplate(null, "packed definitions proof", new GameOptions()).Seat;
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < declarations.Length; i++)
        {
            var entry = declarations[i];
            var (name, key, original) = (entry.Name, entry.ClassKey, entry.Declaration);
            var decoded = Assert.IsType<CardDefinition>(pack.Find(name));
            Assert.True(original.Equals(decoded), $"Packed declaration changed '{name}'.");
            Assert.True(inputs[i].Text.AsSpan().SequenceEqual(DefinitionText.Write(key, decoded)), $"{name}: canonical text drift");
            var built = (Card)DefinitionBuild.Build(decoded, seat);
            Assert.Same(seat, built.Owner);
            Assert.Equal(name, Assert.IsType<CardDefinition>(built.PrintedBuild).Name);
            foreach (var problem in GeneratedDataReview.Problems(repository.GetByName(name)!, decoded))
                problems.TryAdd(problem, $"{name}: {problem}");
        }
        output.WriteLine($"definition texts: {inputs.Count} files, {inputs.Sum(input => input.Text.Length)} bytes, " +
            $"pack {bytes.Length} bytes, sha256 {Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant()}");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Values.Order(StringComparer.Ordinal).Take(40)));
    }

    [Fact]
    public void AResolvedAttackRestrictionKeepsTheCounterDurationAndProtectedKindsInAPack()
    {
        var ban = new EffectDef.ForbidAttack(new Affected.Target(0), AttackedKinds.Player | AttackedKinds.Planeswalker,
            new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = new CounterType("Vow") }]),
            Exact: true);
        var definition = CardDefinition.Instant("Pack Attack Shield", "{W}")
            .Spell(targets => targets.Target(TargetSpec.CreaturePermanent), ban).Build();
        const string key = "PackAttackShield";
        var bytes = DefinitionPackWriter.Write([new DefinitionPackWriter.Input(key, definition.Name, DefinitionText.Write(key, definition))]);
        using var mapping = MemoryMappedFile.CreateNew(null, bytes.Length);
        using (var writer = mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Write))
            writer.Write(bytes);
        var pack = DefinitionPack.Open(() => mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Read));
        Assert.Equal(definition, pack.Find(definition.Name));
    }

    [Fact]
    public void WriterCompilesWithoutAReferenceToTheEngine()
    {
        var path = Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "Definitions", "Storage", "DefinitionPackWriter.cs");
        var syntax = CSharpSyntaxTree.ParseText("using System; using System.Collections.Generic;\n" + File.ReadAllText(path));
        string[] framework = ["System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Memory", "System.Security.Cryptography", "System.Text.Json"];
        var references = framework.Select(name =>
            MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name + ".dll")));
        var compile = CSharpCompilation.Create("DefinitionPackWriterProbe", [syntax], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compile.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }
}
