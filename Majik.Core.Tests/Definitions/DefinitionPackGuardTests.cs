using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Tests.CardData;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class DefinitionPackGuardTests
{
    [Fact]
    public void EveryGeneratedDeclarationRoundTripsThroughOnePack()
    {
        var declarations = CompiledDefinitionDump.CompiledDeclarations().ToArray();
        Assert.NotEmpty(declarations);
        var bytes = DefinitionPackWriter.Write(declarations.Select(row => new DefinitionPackWriter.Input(
            row.ClassKey, row.Name, DefinitionText.Write(row.ClassKey, row.Declaration))));
        // Through a resource's view, the way of the game: each text is copied out of the block by its own offset.
        using var mapping = MemoryMappedFile.CreateNew(null, bytes.Length);
        using (var writer = mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Write))
            writer.Write(bytes);
        var pack = DefinitionPack.Open(() => mapping.CreateViewStream(0, bytes.Length, MemoryMappedFileAccess.Read));
        Assert.Equal(declarations.Length, pack.Count);
        var order = Enumerable.Range(0, declarations.Length).ToArray();
        new System.Random(1729).Shuffle(order);
        foreach (var i in order)
        {
            var (name, _, original) = declarations[i];
            Assert.True(original.Equals(pack.Find(name)), $"Packed declaration changed '{name}'.");
        }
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
