using System.Linq.Expressions;
using System.Reflection;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Definitions.Storage;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The same invalid constructor or factory inputs can run as C# and through the schema.</summary>
internal sealed class RefusedDefinition(Expression<Func<object>> construction)
{
    internal object Direct() => construction.Compile()();

    internal object ThroughSchema()
    {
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
        var explicitMembers = new HashSet<string>(StringComparer.Ordinal);
        var parameters = method.GetParameters();
        for (var i = 0; i < parameters.Length; i++)
            Set(parameters[i].GetCustomAttribute<DefinitionMemberAttribute>()?.Name ?? parameters[i].Name!, arguments[i]);

        if (body is MemberInitExpression init)
            foreach (var assignment in init.Bindings.Cast<MemberAssignment>())
                Set(assignment.Member.Name, assignment.Expression);

        return shape.Construct(parts, explicitMembers);

        void Set(string name, Expression expression)
        {
            var index = Array.FindIndex(shape.Members.ToArray(), m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                throw new InvalidOperationException($"{body.Type.FullName}.{name}: give the refused parameter its schema member name.");
            explicitMembers.Add(shape.Members[index].Name);
            parts[index] = Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile()();
        }
    }
}
