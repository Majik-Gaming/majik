using System.Reflection;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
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
            .Select(read => PutCountersOnTargetFamily.Frame(read)!.Targets[0])
            .Concat(new[] { "target non-Human creature", "target creature or Vehicle you control",
                "target blocking creature", "target attacking or blocking creature" }.Select(Read))
            .Distinct()
            .Where(spec => !spec.Description.EndsWith("without flying", StringComparison.Ordinal))
            .ToArray();
        specs.Should().HaveCountGreaterThan(10);
        var sources = specs.Select(TargetSpecSource.TryWrite).ToArray();
        sources.Should().NotContainNulls();
        sources.Should().OnlyContain(source => !source!.Contains('"', StringComparison.Ordinal));

        Compile(sources!, []).Should().Equal(specs);
    }

    [Fact]
    public void CompiledSourceReconstructsTheControlledCreatureWithoutFlyingFilter()
    {
        var spec = Read("target creature you control without flying");
        var source = TargetSpecSource.TryWrite(spec)!;
        source.Should().Contain("ObjectFilter.YouControl").And.Contain("!ObjectFilter.HasKeyword(\"flying\")");
        Compile([source], TargetSpecSource.NamespacesOf(source)).Should().Equal(spec);
    }

    // The terms of the static group selectors are spelled for a target too: its writer must ask for their namespaces.
    [Theory]
    [InlineData("target blue creature", "Majik.Core.ValueObjects")]
    [InlineData("target creature with a +1/+1 counter on it", "Majik.Core.Counters")]
    public void AWrittenFilterNamesTheNamespacesOfItsTerms(string phrase, string needed)
    {
        var spec = Read(phrase);
        var source = TargetSpecSource.TryWrite(spec)!;
        var namespaces = TargetSpecSource.NamespacesOf(source).ToArray();
        namespaces.Should().Equal(needed);
        Compile([source], namespaces).Should().Equal(spec);

        var when = new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1), Seq.Of(spec));
        var call = ((IAbilitySourceWriter)new PutCountersOnTargetFamily()).TryWriteAbility(when, "Fixture")!.Value;
        call.Namespaces.Should().Contain(namespaces);
        var turn = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), Seq.Of(spec),
            new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBlock)), TimingDef.AnyTime);
        ((IAbilitySourceWriter)new CombatRestrictionThisTurnFamily()).TryWriteAbility(turn, "Fixture")!.Value
            .Namespaces.Should().Contain(namespaces);
    }

    [Fact]
    public void TriggeringPlayerTargetsRoundTripWithoutCapturingAPlayer()
    {
        TargetSpec[] targets = [TargetSpec.ArtifactThatOpponentControls, TargetSpec.PlaneswalkerThatPlayerControls];
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(targets));
        Compile(targets.Select(t => TargetSpecSource.TryWrite(t)!).ToArray(), []).Should().Equal(targets);
        foreach (var target in targets)
        {
            TargetSpecSource.TryWrite(target.UpTo(1)).Should().BeNull();
            TargetSpecSource.TryWrite(target with { Description = "target creature" }).Should().BeNull();
        }
    }

    [Fact]
    public void TheCastManaValueTargetWritesOnlyTheSupportedShape()
    {
        var spec = TargetSpec.OpposingNonlandPermanentWithinCastManaValue;
        DefinitionTargets.RefuseRuntimeBound(Seq.Of(spec));
        var source = TargetSpecSource.TryWrite(spec);
        source.Should().NotBeNull();
        Compile([source!], []).Should().Equal(spec);
        TargetSpecSource.TryWrite(spec.Exactly(1)).Should().BeNull();
        TargetSpecSource.TryWrite(spec.Another()).Should().BeNull();
    }

    private static TargetSpec[] Compile(IReadOnlyList<string> sources, IEnumerable<string> namespaces)
    {
        var tree = CSharpSyntaxTree.ParseText(string.Concat(namespaces.Select(n => $"using {n};\n")) + """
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
        return (TargetSpec[])Assembly.Load(image.ToArray()).GetType("Rebuilt")!.GetMethod("Specs")!.Invoke(null, null)!;
    }

    [Fact]
    public void AnUnsupportedFilterHasNoSource() =>
        TargetSpecSource.TryWrite(Read("target creature that's attacking alone")).Should().BeNull();

    private static TargetSpec Read(string phrase) =>
        Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new Phrase(phrase))
        ?? throw new InvalidOperationException($"The target grammar did not read {phrase}.");
}
