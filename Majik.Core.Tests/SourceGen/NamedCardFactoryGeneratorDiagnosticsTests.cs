using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.SourceGen;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.SourceGen;

/// <summary>
/// The dispatch generator's diagnostics, run on a small compilation against
/// Majik.Core. MJK005 (#3654 stage 1): a factory that declares
/// <c>Create(CardBuildContext)</c> keeps exactly one live path, so any other
/// public <c>Create</c> the dispatcher cannot call is reported.
/// </summary>
public sealed class NamedCardFactoryGeneratorDiagnosticsTests
{
    private const string Usings = """
        using Majik.Core.CardData;
        using Majik.Core.CardData.Factories;
        using Majik.Core.Cards;
        using Majik.Core.Players;
        namespace Zz;
        """;

    [Fact]
    public void ContextFactory_WithAnotherPublicCreate_ReportsMjk005()
    {
        var diagnostics = Run(Usings + """

            [CardName("Zz Probe One")]
            public static class ZzProbeOneFactory
            {
                public static Creature Create(CardBuildContext ctx) => null!;
                public static Creature Create(Player owner, int power) => null!;
            }
            """);

        diagnostics.Should().ContainSingle(d => d.Id == "MJK005")
            .Which.GetMessage().Should().Contain("ZzProbeOneFactory").And.Contain("1 public Create");
    }

    [Fact]
    public void ContextFactory_WhoseOtherCreatesAreInternal_ReportsNothing()
    {
        var diagnostics = Run(Usings + """

            [CardName("Zz Probe Two")]
            public static class ZzProbeTwoFactory
            {
                public static Creature Create(CardBuildContext ctx) => null!;
                internal static Creature Create(Player owner, int power) => null!;
            }
            """);

        diagnostics.Should().NotContain(d => d.Id == "MJK005");
    }

    [Fact]
    public void FactoryWithoutContextCreate_ReportsNothing()
    {
        var diagnostics = Run(Usings + """

            [CardName("Zz Probe Three")]
            public static class ZzProbeThreeFactory
            {
                public static Creature Create(Player owner) => null!;
                public static Creature Create(Player owner, int power) => null!;
            }
            """);

        diagnostics.Should().NotContain(d => d.Id == "MJK005");
    }

    [Fact]
    public void DefinitionCards_ShareALookup_AndKeepTheirTypedPartialCreates()
    {
        var (diagnostics, sources) = RunWithSources(Usings + """

            using Majik.Core.Definitions;
            [CardName("Zz Def One")]
            public static partial class ZzDefOneFactory
            {
                public static CardDefinition Definition { get; } = CardDefinition.Creature("Zz Def One", "{1}", 1, 1).Build();
            }

            [CardName("Zz Def Two")]
            public static partial class ZzDefTwoFactory
            {
                public static CardDefinition Definition { get; } = CardDefinition.Creature("Zz Def Two", "{2}", 2, 2).Build();
            }

            [CardName("Zz Ordinary")]
            public static class ZzOrdinaryFactory
            {
                public static Creature Create(Player owner) => null!;
            }
            """);

        diagnostics.Should().NotContain(d => d.Id == "MJK006" || d.Id == "MJK007");
        var dispatcher = sources.Single(s => s.Contains("partial class NamedCardFactory"));
        const string build = "global::Majik.Core.Definitions.DefinitionBuild.Build";
        var perNameBuildArms = dispatcher.Split($"=> {build}(", StringSplitOptions.None).Length - 1;
        perNameBuildArms.Should().Be(0,
            "the owner and context dispatchers must share the lookup instead of emitting per-name build arms");
        dispatcher.Split("DeclaredDefinitionOf(name)", StringSplitOptions.None).Should().HaveCount(3);
        dispatcher.Should().Contain($"{build}(definition, owner)")
            .And.Contain($"{build}(definition, ctx)")
            .And.Contain("\"Zz Ordinary\" => global::Zz.ZzOrdinaryFactory.Create(owner)");
        dispatcher.Split("\"Zz Def One\" => global::Zz.ZzDefOneFactory.Definition", StringSplitOptions.None)
            .Should().HaveCount(2);
        dispatcher.Split("\"Zz Def Two\" => global::Zz.ZzDefTwoFactory.Definition", StringSplitOptions.None)
            .Should().HaveCount(2);
        sources.Where(s => s.Contains("public static global::Majik.Core.Cards.Creature Create(global::Majik.Core.Players.Player owner)"))
            .Should().HaveCount(2);
    }

    [Fact]
    public void DefinitionCard_WithItsOwnCreate_ReportsMjk006()
    {
        var diagnostics = Run(Usings + """

            using Majik.Core.Definitions;
            [CardName("Zz Def Two")]
            public static partial class ZzDefTwoFactory
            {
                public static CardDefinition Definition { get; } = CardDefinition.Creature("Zz Def Two", "{1}", 1, 1).Build();
                public static Creature Create(Player owner) => null!;
            }
            """);

        diagnostics.Should().ContainSingle(d => d.Id == "MJK006").Which.GetMessage().Should().Contain("ZzDefTwoFactory");
    }

    [Fact]
    public void DefinitionCard_NotPartial_ReportsMjk007()
    {
        var diagnostics = Run(Usings + """

            using Majik.Core.Definitions;
            [CardName("Zz Def Three")]
            public static class ZzDefThreeFactory
            {
                public static CardDefinition Definition { get; } = CardDefinition.Creature("Zz Def Three", "{1}", 1, 1).Build();
            }
            """);

        diagnostics.Should().ContainSingle(d => d.Id == "MJK007").Which.GetMessage().Should().Contain("ZzDefThreeFactory");
    }

    private static ImmutableArray<Diagnostic> Run(string source) => RunWithSources(source).Diagnostics;

    private static (ImmutableArray<Diagnostic> Diagnostics, List<string> Sources) RunWithSources(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(Majik.Core.Cards.Card).Assembly.Location));
        var compilation = CSharpCompilation.Create(
            "ZzGeneratorProbe",
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest)) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        CSharpGeneratorDriver.Create(new NamedCardFactoryGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        return (diagnostics, updated.SyntaxTrees.Select(t => t.ToString()).ToList());
    }
}
