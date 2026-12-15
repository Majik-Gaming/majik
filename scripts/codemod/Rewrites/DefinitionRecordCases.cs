using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// #6085 — the central list of record examples of <c>DefinitionRecordsTests</c>, a field
/// <c>(Type Type, Func&lt;object&gt; Make)[] Makers = [ (typeof(T), () =&gt; expr), ... ]</c>, becomes one small class a row,
/// <c>internal sealed class TCase : RecordCase&lt;T&gt; { protected override T Make() =&gt; expr; }</c>, so that a new record adds a
/// class and no row of a list another pull request edits.
///
/// <para><b>Rewrites</b> the field: each row whose type is written <c>typeof(T)</c> and whose maker is a parameterless lambda with an
/// expression body (or a parameterless method named alone) becomes a class beside it, named after the type and the types it is
/// nested in (<c>EffectDef.Draw</c> becomes <c>EffectDefDrawCase</c>). The expression is kept byte for byte. An expression whose type
/// is a base of <c>T</c> is cast to it. The rows keep their order.</para>
///
/// <para><b>Leaves</b>, with the reason, in a field that stays: a row whose type is not written <c>typeof(T)</c>
/// (<c>x.GetType()</c>, a type no test can name), a maker that is not a parameterless lambda or method name, a type or an expression
/// that does not bind, a name two rows share, and an expression that cannot be a <c>T</c>.</para>
/// </summary>
public sealed class DefinitionRecordCases : Rewrite
{
    public override string Name => "definition-record-cases";

    public override string Description =>
        "each row (typeof(T), () => expr) of a Makers list of record examples becomes a RecordCase<T> class (#6085)";

    public override bool MayApplyTo(string text) => text.Contains("Func<object> Make", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var field in file.Root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            if (field.Declaration.Type is not ArrayTypeSyntax { ElementType: TupleTypeSyntax { Elements.Count: 2 } tuple }
                || tuple.Elements[0].Type.ToString() != "Type" || tuple.Elements[1].Type.ToString() != "Func<object>"
                || field.Declaration.Variables is not [{ Identifier.ValueText: "Makers", Initializer.Value: CollectionExpressionSyntax rows }])
                continue;

            var classes = new List<Made>();
            var left = new List<CollectionElementSyntax>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.Elements)
            {
                if (Convert(file, row, names) is { } made) classes.Add(made);
                else left.Add(row);
            }

            if (classes.Count == 0) continue;
            file.Rewritten(field, $"{classes.Count} row(s) became case classes, {left.Count} left", FileContext.Replace(field, Replacement(file, field, rows, left, classes)));
        }
    }

    /// <summary>The class a row becomes, or null (the reason is reported) when it stays.</summary>
    private static Made? Convert(FileContext file, CollectionElementSyntax row, HashSet<string> names)
    {
        if (row is not ExpressionElementSyntax { Expression: TupleExpressionSyntax { Arguments.Count: 2 } pair })
        {
            file.Skipped(row, "a row that is not a pair (type, maker)");
            return null;
        }

        if (pair.Arguments[0].Expression is not TypeOfExpressionSyntax typeOf)
        {
            file.Skipped(row, "the type is not written typeof(T): write its case by hand");
            return null;
        }

        if (file.Model.GetSymbolInfo(typeOf.Type).Symbol is not INamedTypeSymbol { TypeKind: not TypeKind.Error } record)
        {
            file.Skipped(row, "the type does not bind");
            return null;
        }

        var maker = pair.Arguments[1].Expression;
        string expression;
        ITypeSymbol? made;
        switch (maker)
        {
            case ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0, ExpressionBody: { } body }:
                expression = body.ToString();
                made = file.Model.GetTypeInfo(body).Type;
                break;
            case IdentifierNameSyntax method
                when file.Model.GetSymbolInfo(method).Symbol is IMethodSymbol { Parameters.Length: 0, ReturnsVoid: false } called:
                expression = method.Identifier.Text + "()";
                made = called.ReturnType;
                break;
            default:
                file.Skipped(row, "the maker is not a parameterless lambda with an expression body, or a parameterless method");
                return null;
        }

        if (made is null or { TypeKind: TypeKind.Error })
        {
            file.Skipped(row, "the expression does not bind");
            return null;
        }

        var conversion = file.Model.Compilation.ClassifyConversion(made, record);
        if (!conversion.Exists)
        {
            file.Skipped(row, "the expression cannot be the type");
            return null;
        }

        var written = typeOf.Type.ToString();
        var name = NameOf(record) + "Case";
        if (!names.Add(name))
        {
            file.Skipped(row, $"another row is named {name}");
            return null;
        }

        var value = conversion.IsImplicit ? expression : $"({written})({expression})";
        return new Made(name, written, value);
    }

    /// <summary>A class to write: its name, the type as the row wrote it, and what <c>Make</c> returns.</summary>
    private sealed record Made(string Name, string Type, string Value);

    /// <summary>The type's name with the types it is nested in: <c>EffectDef.Draw</c> is <c>EffectDefDraw</c>.</summary>
    private static string NameOf(INamedTypeSymbol type) =>
        type.ContainingType is { } outer ? NameOf(outer) + type.Name : type.Name;

    /// <summary>The field as it stays (rows left, if any), then the classes, each indented as the field is.</summary>
    private static string Replacement(
        FileContext file, FieldDeclarationSyntax field, CollectionExpressionSyntax rows, List<CollectionElementSyntax> left, List<Made> classes)
    {
        var text = file.Tree.GetText();
        var column = field.SpanStart - text.Lines.GetLineFromPosition(field.SpanStart).Start;
        var indent = new string(' ', column);
        var builder = new StringBuilder();

        if (left.Count > 0)
        {
            builder.Append(text.ToString(new Microsoft.CodeAnalysis.Text.TextSpan(field.SpanStart, rows.OpenBracketToken.Span.End - field.SpanStart)));
            foreach (var row in left) builder.Append('\n').Append(indent).Append("    ").Append(row).Append(',');
            builder.Append('\n').Append(indent).Append("];").Append("\n\n").Append(indent);
        }

        for (var i = 0; i < classes.Count; i++)
        {
            var made = classes[i];
            if (i > 0) builder.Append("\n\n").Append(indent);
            // The expression keeps the indentation it had in the row: its continuation lines sit one step in from the row, as they do from Make.
            builder.Append($"internal sealed class {made.Name} : RecordCase<{made.Type}>\n{indent}{{\n{indent}    protected override {made.Type} Make() => {made.Value};\n{indent}}}");
        }

        return builder.ToString();
    }
}
