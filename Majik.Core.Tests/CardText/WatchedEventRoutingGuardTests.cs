using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class WatchedEventRoutingGuardTests
{
    private const string Prefix = "Majik.Core/CardText/Families/Triggered";
    private static readonly string[] SharedFiles =
    [
        Prefix + "FrameFamily.cs", Prefix + "LineFamily.cs", Prefix + "LineFamily.Source.cs",
        Prefix + "Rows/TriggerProduct.cs", "Majik.Core.Tests/CardText/GeneratedBuilderLiterals.cs",
    ];

    [Fact]
    public void LegacyTriggerCasesOnlyFall()
    {
        var local = TriggerProduct.Events.OfType<WatchedTriggerEventRow>().Select(row => row.TriggerType.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(local);
        Assert.DoesNotContain(References(Ratchet.Working), reference => local.Contains(reference.Event));
        Assert.Empty(Ratchet.Rises("legacy-trigger-cases", tree => References(tree)
            .GroupBy(reference => $"{reference.File}: {reference.Event}", StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal)));
    }

    private static IEnumerable<(string File, string Event)> References(Ratchet.ITree tree)
    {
        foreach (var path in SharedFiles)
        {
            var syntax = CSharpSyntaxTree.ParseText(tree.Read(path) ?? "").GetRoot();
            foreach (var node in syntax.DescendantNodes())
            {
                var name = node switch
                {
                    QualifiedNameSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: nameof(TriggerDef) } } type =>
                        type.Right.Identifier.ValueText,
                    MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: nameof(TriggerDef) } } member =>
                        member.Name.Identifier.ValueText,
                    _ => null,
                };
                if (name is not null) yield return (path, name);
            }
        }
    }

    /// <summary>CR 601.2i, 707.10: <see cref="TriggerDef.NamesExactCast"/> is the one place that knows which events give the
    /// spell that was cast. The frame checks it and the product offers it, so a row that declares it too is a second list.</summary>
    [Fact]
    public void OnlyTheTriggerRecordSaysThatItsEventNamesTheCast()
    {
        var examples = TriggerProduct.Events.OfType<WatchedTriggerEventRow>()
            .SelectMany(row => row.Examples.Select(trigger => (Row: (TriggerEventRow)row, Trigger: trigger)))
            .Append((new YourCastRow(), new TriggerDef.SpellCast(TriggerPlayer.You, null))).ToArray();
        Assert.All(examples, example => Assert.Equal(TriggerOffer.None, example.Row.Offers(example.Trigger) & TriggerOffer.ExactCast));
        Assert.All(examples, example =>
            Assert.Equal(example.Trigger.NamesExactCast, TriggerProduct.EffectWords("", null, example.Trigger).HasExactCast));
        Assert.Contains(examples, example => example.Trigger is TriggerDef.SelfCast && example.Trigger.NamesExactCast);
    }

    [Fact]
    public void ADiscoveredRowRoundTripsItsNamedSource()
    {
        var row = new FixtureRow("named-test");
        var grammar = new Grammar([new FixtureFamily()]);
        var table = WatchedEventRoutes.Build([row], grammar);
        var host = TriggeredLineFamily.Host("Fixture");
        var session = grammar.Start(host);
        var trigger = Assert.IsType<TriggerDef.EntersSelf>(session.Read<TriggerDef>(NodeKind.Trigger, new Phrase("When Fixture wakes")));
        var route = Assert.IsType<FixtureRow>(table.For(trigger));
        Assert.Equal("Fixture", route.PrintedReference(trigger));
        Assert.Equal("new TriggerDef.EntersSelf(CardName)", route.SourceIn(trigger, new DefinitionSourceWriter(host.Name)));
        Assert.Equal("When Fixture wakes", session.Render(NodeKind.Trigger, trigger));
        Assert.Null(table.For(new TriggerDef.SelfCycles()));
    }

    [Fact]
    public void DuplicateRoutesNameBothRows()
    {
        var failure = Assert.Throws<InvalidOperationException>(() =>
            WatchedEventRoutes.Build([new FixtureRow("first-row"), new FixtureRow("second-row")], new Grammar([new FixtureFamily()])));

        Assert.Contains("first-row", failure.Message);
        Assert.Contains("second-row", failure.Message);
    }

    [Fact]
    public void ARowWithoutPrintedOrGeneratedSourceIsRefused()
    {
        var row = new FixtureRow("fixture-row");
        var missingFamily = Assert.Throws<InvalidOperationException>(() => WatchedEventRoutes.Build([row], new Grammar([])));
        Assert.Contains(row.Id, missingFamily.Message);
        Assert.Contains(nameof(TriggerDef.EntersSelf), missingFamily.Message);

        var missingSource = Assert.Throws<InvalidOperationException>(() =>
            WatchedEventRoutes.Build([new FixtureRow("unwritable", writable: false)], new Grammar([new FixtureFamily()])));
        Assert.Contains("unwritable", missingSource.Message);
        Assert.Contains(nameof(TriggerDef.EntersSelf), missingSource.Message);
    }

    private sealed class FixtureRow(string id, bool writable = true) : WatchedTriggerEventRow<TriggerDef.EntersSelf>
    {
        internal override string Id => id;
        internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.EntersSelf("Fixture")];
        internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source;
        internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.EntersSelf)trigger).PrintedReference;
        internal override string SourceReferenceParameter => nameof(TriggerDef.EntersSelf.PrintedReference);
        protected override string? SourceIn(TriggerDef.EntersSelf trigger, DefinitionSourceWriter writer) =>
            writable ? $"new TriggerDef.EntersSelf({writer.Self(trigger.PrintedReference)})" : null;
    }

    private sealed class FixtureFamily : INodeFamily<TriggerDef.EntersSelf>
    {
        public string Id => "trigger.test-wake";
        public NodeKind Kind => NodeKind.Trigger;
        public Type NodeType => typeof(TriggerDef.EntersSelf);
        public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.2");

        public TriggerDef.EntersSelf? Read(Phrase phrase, IGrammar grammar) =>
            phrase.Card is { } card && phrase.Text == $"When {card.Name} wakes" ? new(card.Name) : null;

        public string Render(TriggerDef.EntersSelf node, IRenderer renderer) => $"When {node.PrintedReference} wakes";
    }
}