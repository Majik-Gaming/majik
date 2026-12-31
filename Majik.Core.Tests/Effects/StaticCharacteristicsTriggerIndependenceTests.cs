using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>A firing entering the pending queue is not a characteristic change (CR 603.2, 613.1).
/// A new layer input that reads the queue, stack, or a trigger's firing history must add an
/// invalidation path before it can depend on a firing's publication.</summary>
[Trait("Category", "Guard")]
public sealed class StaticCharacteristicsTriggerIndependenceTests
{
    private static readonly HashSet<string> LayerInputs = new(StringComparer.Ordinal)
    {
        "ConditionDef", "ObjectFilter", "QuantityDef", "Quantity", "LayerPart", "ContinuousEffectDef",
        "ContinuousEffect", "StaticAbilityEffect", "LiveDefinition", "LegacyBoard", "AbilityCondition", "ConditionalSelfGrant",
    };

    private static readonly HashSet<string> TriggerState = new(StringComparer.Ordinal)
    {
        "PendingCount", "QueuedSince", "WaitingOrDelayed", "WaitingNamesStackObject", "HasUnresolvedAbility",
        "HasUnresolvedFrom", "TriggeredAbilityTriggeredEvent", "TurnUses", "TimesUsedOnTurn",
        "Stack", "CurrentlyResolving", "StackResolver", "ObjectsTopFirst",
    };

    [Fact]
    public void LayerInputsDoNotReadTriggerQueueStackOrFiringHistory()
    {
        var core = Path.Combine(Ratchet.RepoRoot(), "Majik.Core");
        var inputs = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(core, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (File: Path.GetRelativePath(core, file), Source: ReadTypes(File.ReadAllText(file))))
            .ToArray();
        var names = new HashSet<string>(LayerInputs, StringComparer.Ordinal);
        foreach (var type in inputs.SelectMany(file => file.Source))
            if (type.Identifier.ValueText.EndsWith("StaticEffect", StringComparison.Ordinal)) names.Add(type.Identifier.ValueText);
        while (true)
        {
            var count = names.Count;
            foreach (var type in inputs.SelectMany(file => file.Source))
                if (type.BaseList is { } bases && bases.Types.Any(parent =>
                        parent.Type.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(name => names.Contains(name.Identifier.ValueText))))
                    names.Add(type.Identifier.ValueText);
            if (names.Count == count) break;
        }

        var violations = inputs.SelectMany(file => Reads(file.Source, names).Select(read => $"{file.File}: {read}"));
        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("scope.You.Game.Services.Triggers.PendingCount > 0", "PendingCount")]
    [InlineData("scope.You.Game?.Services.Stack.IsEmpty == false", "Stack")]
    [InlineData("scope.Source.ObjectState.TimesUsedOnTurn(key, turn) > 0", "TimesUsedOnTurn")]
    public void ADefinitionReadingTheFiringIsRejected(string expression, string input)
    {
        var types = ReadTypes($"sealed record InvalidCondition : ConditionDef {{ bool Evaluate() => {expression}; }}");
        Assert.Equal($"InvalidCondition.Evaluate reads {input}", Assert.Single(Reads(types, new HashSet<string> { "InvalidCondition" })));
    }

    private static TypeDeclarationSyntax[] ReadTypes(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().ToArray();

    private static IEnumerable<string> Reads(IEnumerable<TypeDeclarationSyntax> types, HashSet<string> names)
    {
        foreach (var type in types.Where(type => names.Contains(type.Identifier.ValueText)))
        foreach (var member in type.Members.Where(member => member is not BaseTypeDeclarationSyntax))
        foreach (var reference in member.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var name = reference.Identifier.ValueText;
            if (!TriggerState.Contains(name)) continue;
            var access = reference.Parent as MemberAccessExpressionSyntax;
            if (name != "TriggeredAbilityTriggeredEvent" && access is null && reference.Parent is not MemberBindingExpressionSyntax)
                continue;
            if (access?.Expression is IdentifierNameSyntax { Identifier.ValueText: "ZoneType" }
                or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ZoneType" }) continue;
            // Commander spell mana value and the spells-only layer projection are independent of ability firings.
            if (name == "ObjectsTopFirst" && type.Identifier.ValueText == "SpellManaValue"
                && member is MethodDeclarationSyntax { Identifier.ValueText: "CurrentOf" }) continue;
            if (name == "Stack" && access?.Parent?.Parent?.Parent is InvocationExpressionSyntax call
                && call.Expression.ToString() == "Rules.SpellManaValue.CurrentOf") continue;
            if (name == "Stack" && type.Identifier.ValueText == "LegacyBoard"
                && access?.Parent is MemberAccessExpressionSyntax next
                && (next.Name.Identifier.ValueText == "BeingCast" || next.Parent?.Parent is MemberAccessExpressionSyntax
                    { Name: GenericNameSyntax { Identifier.ValueText: "OfType" } } onlySpells
                    && onlySpells.Name.ToString() == "OfType<Majik.Core.Spells.Spell>")) continue;
            var method = (member as MethodDeclarationSyntax)?.Identifier.ValueText ?? member.Kind().ToString();
            yield return $"{type.Identifier.ValueText}.{method} reads {name}";
        }
    }
}
