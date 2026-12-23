using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// A test that names a hand-written card factory builds the card by name instead, so the factory can be replaced by a
/// definition (<c>replace-factories</c>). No assertion changes.
///
/// <para><b>Rewrites</b> <c>XFactory.Create(owner)</c> to <c>NamedCardFactory.Create("X", owner)</c>, cast to the type
/// the factory declared; a method group <c>XFactory.Create</c> to a lambda that does the same; a constant of the factory
/// to its literal; and drops a <c>using</c> alias or <c>using static</c> of a factory nothing in the file names any
/// more.</para>
///
/// <para><b>Leaves</b>, with the reason: a call with more arguments, any other member, <c>typeof</c> and <c>nameof</c>,
/// and a factory class that registers several cards.</para>
///
/// <para><c>CODEMOD_FACTORIES</c> may name a file with one factory class on each line: only those are sites.</para>
/// </summary>
public sealed class FactoryByName : Rewrite
{
    private const string Factories = "Majik.Core.CardData.Factories";
    private const string Named = "NamedCardFactory";

    private readonly Lazy<HashSet<string>?> _cohort = new(() =>
        Environment.GetEnvironmentVariable("CODEMOD_FACTORIES") is { Length: > 0 } file
            ? [.. File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0)]
            : null);

    public override string Name => "factory-by-name";

    public override string Description => "`XFactory.Create(owner)` and a factory's constants no longer name the factory";

    public override bool MayApplyTo(string text) => text.Contains("Factor", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        var kept = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var imports = new List<(UsingDirectiveSyntax Directive, INamedTypeSymbol Type)>();
        var seen = new HashSet<SyntaxNode>();

        foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (name.FirstAncestorOrSelf<UsingDirectiveSyntax>() is { } directive)
            {
                if ((directive.Alias is not null || directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                    && file.Model.GetSymbolInfo(directive.NamespaceOrType).Symbol is INamedTypeSymbol imported
                    && IsSite(imported) && seen.Add(directive))
                    imports.Add((directive, imported));
                continue;
            }

            var info = file.Model.GetSymbolInfo(name);
            var symbol = info.Symbol ?? (info.CandidateReason == CandidateReason.MemberGroup ? info.CandidateSymbols.FirstOrDefault() : null);
            if (file.Model.GetAliasInfo(name) is { Target: INamedTypeSymbol aliased }) symbol = aliased;
            if (InNameof(name) && info.Symbol is null && info.CandidateSymbols.Length > 0) symbol = info.CandidateSymbols[0];

            switch (symbol)
            {
                case IMethodSymbol { IsStatic: true } method when IsSite(method.ContainingType):
                    if (!Method(file, name, method)) kept.Add(method.ContainingType);
                    break;
                case IFieldSymbol field when IsSite(field.ContainingType):
                    if (!Constant(file, name, field)) kept.Add(field.ContainingType);
                    break;
                case IPropertySymbol property when IsSite(property.ContainingType):
                    file.Skipped(name, $"reads {property.Name}, which is not a constant");
                    kept.Add(property.ContainingType);
                    break;
                // The type on its own: not the left side of a member, which the member reports.
                case INamedTypeSymbol type when IsSite(type) && !IsReceiver(name):
                    file.Skipped(name, $"names the type {type.Name}");
                    kept.Add(type);
                    break;
            }
        }

        foreach (var (directive, type) in imports)
        {
            if (kept.Contains(type)) file.Skipped(directive, $"{type.Name} is still named in this file");
            else file.Rewritten(directive, "import dropped", FileContext.Replace(directive.FullSpan, ""));
        }
    }

    private bool IsSite(INamedTypeSymbol? type) =>
        type is not null && type.ContainingNamespace?.ToDisplayString() == Factories
        && (_cohort.Value is not { } cohort || cohort.Contains(type.Name));

    private static bool IsReceiver(SimpleNameSyntax name)
    {
        SyntaxNode node = name;
        while (node.Parent is QualifiedNameSyntax q && q.Right == node
               || node.Parent is MemberAccessExpressionSyntax m && m.Name == node)
            node = node.Parent!;
        return node.Parent is MemberAccessExpressionSyntax access && access.Expression == node
               || node.Parent is QualifiedNameSyntax qualified && qualified.Left == node;
    }

    private static bool InNameof(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>()
            .Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" });

    // The expression that is the whole reference: the member access around the name, or the name.
    private static ExpressionSyntax Whole(SimpleNameSyntax name) =>
        name.Parent is MemberAccessExpressionSyntax m && m.Name == name ? m : name;

    private static bool Constant(FileContext file, SimpleNameSyntax name, IFieldSymbol field)
    {
        if (InNameof(name)) { file.Skipped(name, $"{field.Name} is inside nameof"); return false; }
        var value = field.HasConstantValue
            ? field.ConstantValue switch
            {
                string s => SymbolDisplay.FormatLiteral(s, quote: true),
                int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                _ => null,
            }
            : null;
        if (value is null) { file.Skipped(name, $"reads {field.Name}, which is not a text, number or bool constant"); return false; }
        file.Rewritten(name, "constant to literal", FileContext.Replace(Whole(name), value));
        return true;
    }

    private static bool Method(FileContext file, SimpleNameSyntax name, IMethodSymbol method)
    {
        var type = method.ContainingType;
        if (InNameof(name)) { file.Skipped(name, $"{method.Name} is inside nameof"); return false; }
        if (method.Name != "Create") { file.Skipped(name, $"calls {method.Name}"); return false; }

        var names = type.GetAttributes()
            .Where(a => a.AttributeClass?.Name == "CardNameAttribute")
            .Select(a => a.ConstructorArguments.FirstOrDefault().Value as string)
            .ToList();
        if (names is not [{ } card]) { file.Skipped(name, $"{type.Name} registers several cards or none"); return false; }

        var reference = Whole(name);
        var literal = SymbolDisplay.FormatLiteral(card, quote: true);
        var position = reference.SpanStart;
        var inScope = file.Model.LookupNamespacesAndTypes(position, name: Named).Length > 0;

        string Build(ITypeSymbol returns, string owner, bool cast)
        {
            var call = $"{Named}.Create({literal}, {owner})";
            return cast && returns.Name != "ICard" ? $"({returns.ToMinimalDisplayString(file.Model, position)}){call}" : call;
        }

        ExpressionSyntax site;
        string text;
        if (reference.Parent is InvocationExpressionSyntax invocation && invocation.Expression == reference)
        {
            if (invocation.ArgumentList.Arguments is not [var argument] || !TakesOwnerAlone(method))
            {
                file.Skipped(name, $"{type.Name}.Create is not a call with the owner alone");
                return false;
            }

            site = invocation;
            var cast = !IsDiscarded(file, invocation);
            text = Build(method.ReturnType, argument.Expression.ToString(), cast);
            if (cast && method.ReturnType.Name != "ICard" && NeedsParentheses(invocation)) text = $"({text})";
        }
        else
        {
            var target = file.Model.GetTypeInfo(reference).ConvertedType as INamedTypeSymbol;
            var chosen = file.Model.GetSymbolInfo(reference).Symbol as IMethodSymbol;
            if (target?.DelegateInvokeMethod is not { Parameters.Length: 1 } || chosen is null || !TakesOwnerAlone(chosen))
            {
                file.Skipped(name, $"{type.Name}.Create as a value whose delegate type is not known");
                return false;
            }

            site = reference;
            text = $"cardOwner => {Build(chosen.ReturnType, "cardOwner", cast: true)}";
        }

        var edits = new List<Edit> { FileContext.Replace(site, text) };
        if (!inScope) edits.Add(Import(file));
        file.Rewritten(name, "built by name", [.. edits]);
        return true;
    }

    private static bool TakesOwnerAlone(IMethodSymbol method) =>
        method.Parameters.Length >= 1 && method.Parameters[0].Type.Name == "Player"
        && method.Parameters.Skip(1).All(p => p.IsOptional);

    // A value nobody takes: a statement, or the body of a lambda that returns nothing. A cast is not a statement.
    private static bool IsDiscarded(FileContext file, InvocationExpressionSyntax call) =>
        call.Parent is ExpressionStatementSyntax
        || call.Parent is LambdaExpressionSyntax lambda && lambda.Body == call
           && file.Model.GetTypeInfo(lambda).ConvertedType is INamedTypeSymbol { DelegateInvokeMethod.ReturnsVoid: true };

    private static bool NeedsParentheses(ExpressionSyntax node) => node.Parent switch
    {
        MemberAccessExpressionSyntax m => m.Expression == node,
        ElementAccessExpressionSyntax e => e.Expression == node,
        ConditionalAccessExpressionSyntax c => c.Expression == node,
        PostfixUnaryExpressionSyntax => true,
        _ => false,
    };

    private static Edit Import(FileContext file)
    {
        var last = ((CompilationUnitSyntax)file.Root).Usings.LastOrDefault(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None));
        const string directive = "using Majik.Core.CardData;";
        return last is not null
            ? new Edit(new TextSpan(last.Span.End, 0), file.Eol + directive)
            : new Edit(new TextSpan(file.Root.SpanStart, 0), directive + file.Eol);
    }
}
