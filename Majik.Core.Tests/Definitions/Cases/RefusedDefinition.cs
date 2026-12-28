using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Definitions.Storage;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The same invalid constructor or factory inputs can run as C# and as definition text.</summary>
internal sealed class RefusedDefinition(Expression<Func<object>> construction, string? text = null)
{
    internal object Direct() => construction.Compile()();

    internal object? ThroughText(Type slot)
    {
        if (text is not null)
            return DefinitionText.ReadValue(Encoding.UTF8.GetBytes(text), slot);

        var body = construction.Body is UnaryExpression { NodeType: ExpressionType.Convert } box
            ? box.Operand : construction.Body;
        var (method, arguments) = body switch
        {
            NewExpression value => ((MethodBase)value.Constructor!, value.Arguments),
            MemberInitExpression initialized => (initialized.NewExpression.Constructor!, initialized.NewExpression.Arguments),
            MethodCallExpression call => (call.Method, call.Arguments),
            _ => throw new InvalidOperationException("A refused definition needs a constructor or a factory call."),
        };

        var shape = DefinitionSchema.Shared.Get(body.Type);
        var parts = shape.TakeApart(DefinitionCases.All[body.Type].Example());
        var parameters = method.GetParameters();
        for (var i = 0; i < parameters.Length; i++)
            Set(parameters[i].GetCustomAttribute<DefinitionMemberAttribute>()?.Name ?? parameters[i].Name!, arguments[i]);

        if (body is MemberInitExpression init)
            foreach (var assignment in init.Bindings.Cast<MemberAssignment>())
                Set(assignment.Member.Name, assignment.Expression);

        // Build the object syntax here so the invalid constructor inputs never pass through the writer's
        // record construction or default elision. Only the individual supplied values use the writer.
        var members = shape.Members.Select((member, index) =>
            JsonSerializer.Serialize(member.TextName) + ": " + Input(member.Type, parts[index]));
        return DefinitionText.ReadValue(Encoding.UTF8.GetBytes("{" + string.Join(", ", members) + "}"), slot);

        void Set(string name, Expression expression)
        {
            var index = Array.FindIndex(shape.Members.ToArray(), m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                throw new InvalidOperationException($"{body.Type.FullName}.{name}: give the refused parameter its schema member name.");
            parts[index] = Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile()();
        }
    }
    private static string Input(Type slot, object? value)
    {
        if (value is null)
            return "null";
        if (value is Enum symbol && !Enum.IsDefined(symbol.GetType(), value)
            && !symbol.GetType().IsDefined(typeof(FlagsAttribute), false))
            return symbol.ToString("D");

        // A runtime-only selector has no legal value representation in a definition.
        return DefinitionSchema.Shared.Types.Contains(value.GetType())
            ? Encoding.UTF8.GetString(DefinitionText.WriteValue(slot, value)).TrimEnd()
            : JsonSerializer.Serialize(DefinitionSchema.Tag(value.GetType()));
    }
}
