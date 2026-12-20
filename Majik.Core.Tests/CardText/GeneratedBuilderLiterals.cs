using System.Collections.Frozen;
using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Core.Tests.CardText;

/// <summary>Classifies string values in the syntax the definition writers emit. The approved inputs name
/// the engine declaration and parameter. The declarations supply the actual argument order and names.</summary>
internal sealed partial class GeneratedBuilderLiterals(CardEntity? suppliedCard)
{
    private enum Rule
    {
        Refuse, SacrificeNoun, TapNoun, FlavorWord, Source, ThisObject, Keyword, Marker, PlainKeyword,
        FilterKeyword, KeywordSequence, SequenceItem, TargetCreature, TargetsLambda, EmptyMana,
    }

    private static readonly FrozenDictionary<string, Call[]> Constructors = new[]
    {
        Constructor(typeof(CostDef.Sacrifice), "noun", Rule.SacrificeNoun),
        Constructor(typeof(CostDef.TapPermanents), "noun", Rule.TapNoun),
        Constructor(typeof(ActivatedAbilityDef), "flavorWord", Rule.FlavorWord),
        Constructor(typeof(Affected.ThisObject), nameof(Affected.ThisObject.PrintedReference), Rule.ThisObject),
        Constructor(typeof(TriggerDef.EntersSelf), nameof(TriggerDef.EntersSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.DiesSelf), nameof(TriggerDef.DiesSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.AttacksSelf), nameof(TriggerDef.AttacksSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersOrDiesSelf), nameof(TriggerDef.EntersOrDiesSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersOrAttacksSelf), nameof(TriggerDef.EntersOrAttacksSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.CombatDamageSelf), nameof(TriggerDef.CombatDamageSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.ObjectEnters), nameof(TriggerDef.ObjectEnters.PrintedReference), Rule.Source),
        Constructor(typeof(DurationDef.Conditional), "sourceWords", Rule.Source),
        Constructor(typeof(AbilityDef.Keyword), nameof(AbilityDef.Keyword.Name), Rule.Keyword),
        Constructor(typeof(EffectDef.CreateCreatureTokens), nameof(EffectDef.CreateCreatureTokens.Keywords), Rule.KeywordSequence),
        Constructor(typeof(EffectDef.AnimateSelf), nameof(EffectDef.AnimateSelf.Keywords), Rule.KeywordSequence),
    }.SelectMany(entry => Names(entry.Owner).Select(name => (name, entry.Calls)))
        .ToFrozenDictionary(entry => entry.name, entry => entry.Calls, StringComparer.Ordinal);

    private static readonly Call[] WithKeyword = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.WithKeyword), "keyword", Rule.Marker);
    private static readonly Call[] Grant = Methods(typeof(EffectDef), nameof(EffectDef.Grant), "keywords", Rule.Keyword);
    private static readonly Call[] AddKeywords = Methods(typeof(AbilityChange), nameof(AbilityChange.AddKeywords), "keywords", Rule.PlainKeyword);
    private static readonly Call[] HasKeyword = Methods(typeof(ObjectFilter), nameof(ObjectFilter.HasKeyword), "keyword", Rule.FilterKeyword);
    private static readonly Call[] Target = Methods(typeof(TargetListBuilder), nameof(TargetListBuilder.Target), "phrase", Rule.TargetCreature);
    private static readonly Call[] Sequence = Methods(typeof(Seq), nameof(Seq.Of), "items", Rule.SequenceItem);
    private static readonly FrozenDictionary<string, Call[]> CardFactories = typeof(CardDefinition)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(method => method.ReturnType == typeof(CardDefinitionBuilder))
        .GroupBy(method => method.Name, StringComparer.Ordinal)
        .ToFrozenDictionary(group => group.Key, group => group.Select(method => new Call(method, "manaCost", Rule.EmptyMana)).ToArray(), StringComparer.Ordinal);
    private static readonly FrozenSet<string> FluentMethods = typeof(CardDefinitionBuilder)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(method => method.ReturnType == typeof(CardDefinitionBuilder)).Select(method => method.Name)
        .Append(nameof(CrewDefinitions.WithCrew)).ToFrozenSet(StringComparer.Ordinal);
    private static readonly Call[] Activated = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.Activated), "targets", Rule.TargetsLambda);
    private static readonly Call[] Spell = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.Spell), "targets", Rule.TargetsLambda);

    private static readonly FrozenSet<string> Keywords = KeywordNames.All.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private TypeDeclarationSyntax? _cardType;
    private CardEntity? _card;
    private string? _lastReference;
    private bool _isLastReference;

    public bool Allows(LiteralExpressionSyntax literal)
    {
        if (!literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.ContainsDiagnostics) return false;
        var value = literal.Token.ValueText;
        if (ManaCostFamily.IsCost(value)) return true; // Mana symbols also appear in mana-option lists.
        if (literal.Parent is EqualsValueClauseSyntax
            { Parent: VariableDeclaratorSyntax { Identifier.ValueText: "CardName", Parent.Parent: FieldDeclarationSyntax field } }
            && field.Modifiers.Any(SyntaxKind.ConstKeyword) && field.Declaration.Type is PredefinedTypeSyntax type
            && type.Keyword.IsKind(SyntaxKind.StringKeyword))
            return suppliedCard is null || value == suppliedCard.Name;

        var rule = literal.Parent switch
        {
            ArgumentSyntax argument => ArgumentRule(argument),
            AssignmentExpressionSyntax assignment => InitializerRule(assignment),
            _ => Rule.Refuse,
        };
        return rule switch
        {
            Rule.SacrificeNoun => SacrificeNoun().IsMatch(value),
            Rule.TapNoun => PermanentNoun.Parse(value) is not null,
            Rule.FlavorWord => ActivatedFrameFamily.IsAbilityWord(value) || PrintedLabel(literal, value),
            Rule.Source => SourceReference(literal, value),
            Rule.ThisObject => value == "it" || SourceReference(literal, value),
            Rule.Keyword => IsPlainKeyword(value) || IsProtection(value),
            Rule.Marker => IsPlainKeyword(value) || KeywordMarkers.IsIntrinsicCombatMarker(value),
            Rule.PlainKeyword or Rule.SequenceItem => IsPlainKeyword(value),
            Rule.FilterKeyword => Keywords.Contains(value),
            Rule.TargetCreature => value == "target creature",
            Rule.EmptyMana => value.Length == 0,
            _ => false,
        };
    }

    private static Rule ArgumentRule(ArgumentSyntax argument)
    {
        if (argument.Parent is not ArgumentListSyntax list) return Rule.Refuse;
        if (list.Parent is ObjectCreationExpressionSyntax created)
            return ConstructorRule(created, list, argument);
        if (list.Parent is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } call)
            return Rule.Refuse;
        if (member.Name is GenericNameSyntax && member.Name.Identifier.ValueText != nameof(Seq.Of)) return Rule.Refuse;
        return member.Name.Identifier.ValueText switch
        {
            nameof(CardDefinitionBuilder.WithKeyword) when IsCardBuilder(member.Expression) => Bind(WithKeyword, list, argument),
            nameof(EffectDef.Grant) when NamesType(member.Expression, typeof(EffectDef)) => Bind(Grant, list, argument),
            nameof(AbilityChange.AddKeywords) when NamesType(member.Expression, typeof(AbilityChange)) => Bind(AddKeywords, list, argument),
            nameof(ObjectFilter.HasKeyword) when NamesType(member.Expression, typeof(ObjectFilter)) => Bind(HasKeyword, list, argument),
            nameof(TargetListBuilder.Target) when IsTargetBuilder(member.Expression) => Bind(Target, list, argument),
            nameof(Seq.Of) when NamesType(member.Expression, typeof(Seq)) && IsStringSequence(member.Name)
                && call.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: ObjectCreationExpressionSyntax owner } parameters } sequence
                && ConstructorRule(owner, parameters, sequence) == Rule.KeywordSequence => Bind(Sequence, list, argument),
            var name when NamesType(member.Expression, typeof(CardDefinition)) && CardFactories.TryGetValue(name, out var factory)
                => Bind(factory, list, argument),
            _ => Rule.Refuse,
        };
    }

    private static Rule ConstructorRule(ObjectCreationExpressionSyntax owner, ArgumentListSyntax list, ArgumentSyntax argument) =>
        Constructors.TryGetValue(NameOf(owner.Type), out var constructors) ? Bind(constructors, list, argument) : Rule.Refuse;

    private static Rule InitializerRule(AssignmentExpressionSyntax assignment)
    {
        if (assignment.Left is not IdentifierNameSyntax member || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
            || assignment.Parent is not InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax owner } initializer
            || initializer.ContainsDiagnostics || !initializer.IsKind(SyntaxKind.ObjectInitializerExpression)
            || initializer.Expressions.OfType<AssignmentExpressionSyntax>().Count(item =>
                item.Left is IdentifierNameSyntax name && name.Identifier.ValueText == member.Identifier.ValueText) != 1)
            return Rule.Refuse;
        return member.Identifier.ValueText switch
        {
            nameof(TriggeredAbilityDef.Word) when NamesType(owner.Type, typeof(TriggeredAbilityDef)) => Rule.FlavorWord,
            nameof(EffectDef.DealDamage.PrintedSource) when NamesType(owner.Type, typeof(EffectDef.DealDamage)) => Rule.Source,
            _ => Rule.Refuse,
        };
    }

    private static bool IsCardBuilder(ExpressionSyntax expression)
    {
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member })
        {
            if (NamesType(member.Expression, typeof(CardDefinition))) return CardFactories.ContainsKey(member.Name.Identifier.ValueText);
            if (!FluentMethods.Contains(member.Name.Identifier.ValueText)) return false;
            expression = member.Expression;
        }
        return false;
    }

    private static bool IsTargetBuilder(ExpressionSyntax expression)
    {
        // A fluent series of declarations returns the same TargetListBuilder.
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member }
               && member.Name.Identifier.ValueText == nameof(TargetListBuilder.Target)) expression = member.Expression;
        if (expression is not IdentifierNameSyntax identifier) return false;
        var lambda = expression.FirstAncestorOrSelf<LambdaExpressionSyntax>();
        var parameter = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [var only] } => only,
            _ => null,
        };
        if (parameter?.Identifier.ValueText != identifier.Identifier.ValueText
            || lambda!.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax
                { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } method } } list } argument
            || !IsCardBuilder(method.Expression)) return false;
        var signatures = method.Name.Identifier.ValueText switch
        {
            nameof(CardDefinitionBuilder.Activated) => Activated,
            nameof(CardDefinitionBuilder.Spell) => Spell,
            _ => [],
        };
        return Bind(signatures, list, argument) == Rule.TargetsLambda;
    }

    private static bool IsStringSequence(SimpleNameSyntax name) => name is IdentifierNameSyntax
        || name is GenericNameSyntax { TypeArgumentList.Arguments: [var element] }
        && (element is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.StringKeyword } || NamesType(element, typeof(string)));

    private bool SourceReference(SyntaxNode location, string value)
    {
        var row = CardAt(location);
        if (row is null || value == SelfReference.Mark) return false;
        if (value != _lastReference)
        {
            _lastReference = value;
            _isLastReference = SelfReference.IsWholeReference(value, row);
        }
        return _isLastReference;
    }

    private bool PrintedLabel(SyntaxNode location, string value) => CardAt(location) is { } card
        && PrintedLines.Of(card).Any(line => line.RecordText.StartsWith(value + " — ", StringComparison.Ordinal));

    private CardEntity? CardAt(SyntaxNode location)
    {
        if (suppliedCard is not null) return suppliedCard;
        var type = location.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        if (ReferenceEquals(_cardType, type)) return _card;
        _cardType = type;
        _lastReference = null;
        _card = PrintedCardName(type) is { } name ? EmbeddedCardRepository.Shared.GetByName(name) : null;
        return _card;
    }

    private static string? PrintedCardName(TypeDeclarationSyntax? type)
    {
        if (type is null) return null;
        string? result = null;
        foreach (var member in type.Members)
        {
            if (member is not FieldDeclarationSyntax field || !field.Modifiers.Any(SyntaxKind.ConstKeyword)) continue;
            foreach (var variable in field.Declaration.Variables)
            {
                if (variable.Identifier.ValueText != "CardName") continue;
                if (result is not null || variable.Initializer?.Value is not LiteralExpressionSyntax name
                    || !name.IsKind(SyntaxKind.StringLiteralExpression)) return null;
                result = name.Token.ValueText;
            }
        }
        return result;
    }

    private static bool IsPlainKeyword(string value) => Keywords.TryGetValue(value, out var printed) && value == printed;

    private static bool IsProtection(string value) => value.StartsWith(KeywordNames.ProtectionPrefix, StringComparison.Ordinal)
        && ProtectionQuality.Parse(value) is { Count: > 0 } qualities && qualities.All(quality => quality.IsKnown);

    [GeneratedRegex("^an? [A-Za-z]+$")]
    private static partial Regex SacrificeNoun();

    private static (Type Owner, Call[] Calls) Constructor(Type owner, string parameter, Rule rule) =>
        (owner, RulesFor(owner.GetConstructors(), parameter, rule));

    private static Call[] Methods(Type owner, string name, string parameter, Rule rule) =>
        RulesFor(owner.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.Name == name), parameter, rule);

    private static Call[] RulesFor(IEnumerable<MethodBase> declarations, string parameter, Rule rule)
    {
        var signatures = declarations.Select(declaration => new Call(declaration, parameter, rule)).Where(call => call.HasRule).ToArray();
        if (signatures.Length == 0) throw new InvalidOperationException($"No builder signature declares {parameter}.");
        return signatures;
    }

    private static Rule Bind(Call[] candidates, ArgumentListSyntax list, ArgumentSyntax argument)
    {
        if (list.ContainsDiagnostics) return Rule.Refuse;
        Rule? matched = null;
        var ordinal = list.Arguments.IndexOf(argument);
        foreach (var candidate in candidates)
        {
            if (!candidate.TryBind(list.Arguments, ordinal, out var rule)) continue;
            if (matched is not null) return Rule.Refuse;
            matched = rule;
        }
        return matched ?? Rule.Refuse;
    }

    private static IEnumerable<string> Names(Type type)
    {
        yield return type.DeclaringType is { } owner ? $"{owner.Name}.{type.Name}" : type.Name;
        var full = type.FullName!.Replace('+', '.');
        yield return full;
        yield return $"global::{full}";
    }

    private static string NameOf(SyntaxNode syntax) => syntax is IdentifierNameSyntax name ? name.Identifier.ValueText : syntax.ToString();

    private static bool NamesType(SyntaxNode syntax, Type type)
    {
        if (syntax is IdentifierNameSyntax name) return type.DeclaringType is null && name.Identifier.ValueText == type.Name;
        if (syntax is not (QualifiedNameSyntax or AliasQualifiedNameSyntax or MemberAccessExpressionSyntax)) return false;
        var written = NameOf(syntax);
        foreach (var candidate in Names(type))
            if (candidate == written) return true;
        return false;
    }

    private sealed class Call
    {
        private readonly Parameter[] _parameters;

        internal Call(MethodBase declaration, string parameter, Rule rule) => _parameters = declaration.GetParameters()
            .Select(input =>
            {
                var isParams = input.IsDefined(typeof(ParamArrayAttribute));
                var destination = input.Name == parameter && MatchesType(input.ParameterType, isParams, rule) ? rule : Rule.Refuse;
                return new Parameter(input.Name!, input.IsOptional, isParams, destination);
            }).ToArray();

        internal bool HasRule => _parameters.Any(input => input.Rule != Rule.Refuse);

        private static bool MatchesType(Type type, bool isParams, Rule rule) => rule switch
        {
            Rule.KeywordSequence => type == typeof(Seq<string>),
            Rule.SequenceItem => isParams && type.IsArray && type.GetElementType() is { IsGenericParameter: true },
            Rule.TargetsLambda => type == typeof(Action<TargetListBuilder>),
            _ => type == typeof(string) || isParams && type == typeof(string[]),
        };

        internal bool TryBind(SeparatedSyntaxList<ArgumentSyntax> arguments, int literalOrdinal, out Rule rule)
        {
            rule = Rule.Refuse;
            Span<bool> occupied = stackalloc bool[_parameters.Length];
            occupied.Clear();
            var reordered = false;
            var namedParams = false;
            var last = _parameters.Length - 1;
            for (var ordinal = 0; ordinal < arguments.Count; ordinal++)
            {
                var argument = arguments[ordinal];
                if (argument.RefKindKeyword.RawKind != 0) return false;
                var parameter = ordinal;
                if (argument.NameColon is { Name.Identifier.ValueText: var named })
                {
                    parameter = FindParameter(named);
                    if (parameter < 0 || occupied[parameter]) return false;
                    reordered |= parameter != ordinal;
                    namedParams |= _parameters[parameter].Params;
                }
                else
                {
                    if (reordered || last < 0) return false;
                    if (parameter > last && _parameters[last].Params && !namedParams) parameter = last;
                    if (parameter > last || (occupied[parameter] && (!_parameters[parameter].Params || namedParams))) return false;
                }
                occupied[parameter] = true;
                if (ordinal == literalOrdinal) rule = _parameters[parameter].Rule;
            }

            for (var index = 0; index < occupied.Length; index++)
                if (!occupied[index] && !_parameters[index].Optional && !_parameters[index].Params) return false;
            return true;
        }

        private int FindParameter(string name)
        {
            for (var i = 0; i < _parameters.Length; i++)
                if (_parameters[i].Name == name) return i;
            return -1;
        }
    }

    private readonly record struct Parameter(string Name, bool Optional, bool Params, Rule Rule);
}
