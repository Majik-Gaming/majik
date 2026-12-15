using Majik.Core.CardText;
using Majik.Core.Layers;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6076 — a family writes its own abilities; the file every family shares does not. <c>DefinitionSource</c> (the file
/// envelope), <c>AbilitySource</c> (the one-match resolver) and <c>DefinitionLiterals</c> must not switch over the shape of an
/// ability, test an ability's type, or name a family: the day one does, seven family pull requests out of thirty edit it
/// again and conflict. The check reads the syntax of the files, so it holds for a shape and a family that do not exist
/// yet, with no list of the known writers.
/// </summary>
[Trait("Category", "Guard")]
public sealed class DefinitionWriterGuardTests
{
    private static readonly string[] SharedFiles = ["DefinitionSource.cs", "AbilitySource.cs", "DefinitionLiterals.cs"];

    private static string Folder => Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "CardText");

    // The types of the families and of the writers: the classes the shared files must not name.
    private static readonly Lazy<IReadOnlySet<string>> FamilyTypes = new(() =>
        typeof(AbilityDef).Assembly.GetTypes()
            .Where(t => typeof(INodeFamily).IsAssignableFrom(t) || typeof(WholeLineFamily).IsAssignableFrom(t))
            .Select(t => t.Name.Split('`')[0]).ToHashSet(StringComparer.Ordinal));

    // The records an ability is made of, and the families: naming one in a pattern, a cast, a typeof, a new or as a
    // member's owner is a switch over a shape or a reference to a family.
    private static readonly Lazy<IReadOnlySet<string>> ModelTypes = new(() =>
    {
        var engine = typeof(AbilityDef).Assembly;
        string[] namespaces = ["Majik.Core.Definitions", "Majik.Core.Layers", "Majik.Core.Targeting", "Majik.Core.CardText.Families"];
        return engine.GetTypes().Where(t => t.Namespace is not null && namespaces.Contains(t.Namespace, StringComparer.Ordinal))
            .Select(t => t.Name.Split('`')[0]).Concat(FamilyTypes.Value).ToHashSet(StringComparer.Ordinal);
    });

    // The ids and names the families answer to: a string literal of one is an inventory of a family by name.
    private static readonly Lazy<IReadOnlySet<string>> FamilyNames = new(() =>
        DefinitionGenerator.Readers.SelectMany(f => new[] { f.Id, f.Name, f.GetType().FullName! })
            .Concat(FamilyTypes.Value).ToHashSet(StringComparer.Ordinal));

    // An ability subtype has no place in the envelope, even behind a namespace, a using alias,
    // a generic filter or a switch on GetType().Name. The resolver may name the base AbilityDef.
    private static readonly Lazy<IReadOnlySet<string>> Shapes = new(() =>
        typeof(AbilityDef).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(AbilityDef)))
            .SelectMany(t => new[] { t.Name, t.FullName! }).ToHashSet(StringComparer.Ordinal));

    [Fact]
    public void TheSharedFilesOfTheWriter_HaveNoSwitchOverAnAbilityAndNameNoFamily()
    {
        var problems = SharedFiles.SelectMany(file => Violations(File.ReadAllText(Path.Combine(Folder, file)))
            .Select(problem => $"{file}:{problem}")).ToArray();

        Assert.True(problems.Length == 0,
            "A family writes the ability it defines (IAbilitySourceWriter, next to its Define); the shared files hold the file's "
            + "envelope and the one-match resolver, never a shape or a family.\n" + string.Join("\n", problems));
    }

    [Theory]
    [InlineData("class C { string W(AbilityDef a) => a switch { AbilityDef.Keyword { Value: null } k => k.Name, _ => \"\" }; }", "pattern")]
    [InlineData("class C { string W(AbilityDef a) => a switch { TriggeredAbilityDef t => \"t\", _ => \"\" }; }", "pattern")]
    [InlineData("class C { string W(AbilityDef a) { switch (a) { case EquipDef e: return \"e\"; } return \"\"; } }", "pattern")]
    [InlineData("class C { bool W(AbilityDef a) => a switch { Majik.Core.Definitions.EquipDef e => true, _ => false }; }", "shape")]
    [InlineData("using E = global::Majik.Core.Definitions.EquipDef; class C { bool W(AbilityDef a) => a is E; }", "shape")]
    [InlineData("class C { object W(IEnumerable<AbilityDef> all) => all.OfType<EquipDef>(); }", "shape")]
    [InlineData("class C { bool W(AbilityDef a) => a.GetType().Name switch { \"EquipDef\" => true, _ => false }; }", "shape")]
    [InlineData("class C { string[] Writers = [\"EquipFamily\"]; }", "family")]
    [InlineData("class C { bool W(AbilityDef a) => a is EquipDef; }", "pattern")]
    [InlineData("class C { bool W(AbilityDef a) => a is AbilityDef.Static { CharacteristicDefining: false }; }", "pattern")]
    [InlineData("class C { bool W(AbilityDef a) => a is { Effect: EffectDef.Regenerate }; }", "pattern")]
    [InlineData("class C { bool W(TriggeredAbilityDef a) => a is { When: TriggerDef.DiesSelf }; }", "pattern")]
    [InlineData("class C { bool W(ActivatedAbilityDef a) => a is { Costs: [CostDef.Mana m] }; }", "pattern")]
    [InlineData("class C { object W(AbilityDef a) => a as EquipDef; }", "cast")]
    [InlineData("class C { object W(AbilityDef a) => (EquipDef)a; }", "cast")]
    [InlineData("class C { object W() => typeof(EquipDef); }", "typeof")]
    [InlineData("class C { object W() => new CombatKeywordFamily(); }", "family")]
    [InlineData("class C { object W() => DiesDrawFamily.Ability(null); }", "family")]
    [InlineData("class C { object W() => EquippedCreatureGetsFamily.Name; }", "family")]
    [InlineData("class C { IReadOnlyList<WholeLineFamily> W() => [new EquipFamily()]; }", "family")]
    [InlineData("class C { object W() => \"combat-keyword\"; }", "family name")]
    [InlineData("class C { object W() => \"line.equip\"; }", "family name")]
    public void ASwitchOverAnAbility_OrAReferenceToAFamily_InASharedFile_IsFound(string source, string kind) =>
        Assert.Contains(Violations(source), problem => problem.Contains(kind, StringComparison.Ordinal));

    [Fact]
    public void TheShapeOfTheOldWriter_IsFound_AsManyTimesAsItHadArms()
    {
        const string old = """
            class C
            {
                string W(AbilityDef ability) => ability switch
                {
                    AbilityDef.Keyword { Value: null } keyword => "",
                    TriggeredAbilityDef { When: TriggerDef.EntersSelf, Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed amount }, Targets.Count: 0 } => "",
                    ActivatedAbilityDef { Costs: [CostDef.Mana mana], Effect: EffectDef.Regenerate { Who: Affected.ThisObject self } } frame
                        when ManaCostFamily.IsCost(mana.Cost) && frame == RegenerateSelfFamily.Frame(mana.Cost, self) => "",
                    AbilityDef.Static fixedAbility when EquippedChange(fixedAbility) is { } change => "",
                    EquipDef equip => "",
                    _ => throw new NotSupportedException(),
                };
            }
            """;

        Assert.True(Violations(old).Count() >= 8, "the arms of the old switch are not found");
    }

    [Theory]
    [InlineData("class C { string W(CardType primary) => primary switch { CardType.Creature => \"c\", CardType.Land => \"l\", _ => \"x\" }; }")]
    [InlineData("class C { string W(AbilityDef ability, int index) => Resolve(ability, index); }")]
    [InlineData("class C { object W(IEnumerable<object> all) => all.Where(f => f is IAbilitySourceWriter).ToArray(); }")]
    [InlineData("class C { string W(string text, int n) => text switch { \"a\" => \"b\", _ when n > 3 => \"c\", _ => \"\" }; }")]
    [InlineData("class C { bool W(AbilitySourceCall? call) => call is { } c && c.Call.Length > 0; }")]
    public void ASwitchOverSomethingElse_IsNotFound(string source) => Assert.Empty(Violations(source));

    private static IEnumerable<string> Violations(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case PatternSyntax pattern when ModelTypeOf(pattern) is { } name:
                    yield return $"{Line(node)}: pattern over {name}";
                    break;
                case CastExpressionSyntax cast when Leftmost(cast.Type) is { } name && ModelTypes.Value.Contains(name):
                    yield return $"{Line(node)}: cast to {name}";
                    break;
                case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.IsExpression) && Leftmost(binary.Right) is { } name
                    && ModelTypes.Value.Contains(name):
                    yield return $"{Line(node)}: pattern is {name}";
                    break;
                case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AsExpression) && Leftmost(binary.Right) is { } name
                    && ModelTypes.Value.Contains(name):
                    yield return $"{Line(node)}: cast to {name}";
                    break;
                case TypeOfExpressionSyntax typeOf when Leftmost(typeOf.Type) is { } name && ModelTypes.Value.Contains(name):
                    yield return $"{Line(node)}: typeof {name}";
                    break;
                case IdentifierNameSyntax identifier when FamilyTypes.Value.Contains(identifier.Identifier.ValueText):
                    yield return $"{Line(node)}: names the family {identifier.Identifier.ValueText}";
                    break;
                case SimpleNameSyntax name when Shapes.Value.Contains(name.Identifier.ValueText):
                    yield return $"{Line(node)}: names the ability shape {name.Identifier.ValueText}";
                    break;
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression)
                    && Shapes.Value.Contains(literal.Token.ValueText):
                    yield return $"{Line(node)}: ability shape '{literal.Token.ValueText}'";
                    break;
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression)
                    && FamilyNames.Value.Contains(literal.Token.ValueText):
                    yield return $"{Line(node)}: family name '{literal.Token.ValueText}'";
                    break;
            }
        }

        int Line(SyntaxNode node) => tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
    }

    // The record or family a pattern names, when it names one: the leftmost name of its type, or of its constant.
    private static string? ModelTypeOf(PatternSyntax pattern)
    {
        var name = pattern switch
        {
            TypePatternSyntax p => Leftmost(p.Type),
            DeclarationPatternSyntax p => Leftmost(p.Type),
            RecursivePatternSyntax { Type: { } type } => Leftmost(type),
            ConstantPatternSyntax p => Leftmost(p.Expression),
            _ => null,
        };
        return name is not null && ModelTypes.Value.Contains(name) ? name : null;
    }

    private static string? Leftmost(SyntaxNode node) => node switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        QualifiedNameSyntax qualified => Leftmost(qualified.Left),
        AliasQualifiedNameSyntax alias => Leftmost(alias.Name),
        MemberAccessExpressionSyntax access => Leftmost(access.Expression),
        NullableTypeSyntax nullable => Leftmost(nullable.ElementType),
        _ => null,
    };
}
