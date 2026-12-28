using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions.Storage;

/// <summary>Reads semantic properties and runs real constructors, factories and init accessors.
/// Fields are inspected solely to audit coverage.</summary>
internal sealed partial class DefinitionShape
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const BindingFlags Invoke = BindingFlags.DoNotWrapExceptions;

    internal sealed record Member(string Name, Type Type, PropertyInfo? Property)
    {
        internal bool CanInitialize => Property?.SetMethod is { IsPrivate: false } setter
            && setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
        internal bool IsRequired => Property?.IsDefined(typeof(RequiredMemberAttribute)) == true;
    }

    private sealed record Route(MethodBase Method, int[] ParameterMembers, int[] Initializers);

    internal static IEnumerable<Member> StoredMembers(Type type)
    {
        var properties = type.GetProperties(Instance);
        var members = new HashSet<PropertyInfo>();
        for (var owner = type; owner is not null; owner = owner.BaseType)
        {
            var ownedProperties = owner == type ? properties : owner.GetProperties(Instance);
            foreach (var field in owner.GetFields(Instance | BindingFlags.DeclaredOnly))
            {
                var name = field.GetCustomAttribute<DefinitionMemberAttribute>()?.Name ?? FieldName(field);
                var property = ownedProperties.FirstOrDefault(p => p.Name == name)
                    ?? ownedProperties.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (field.IsDefined(typeof(DefinitionDerivedAttribute)) ||
                    property?.IsDefined(typeof(DefinitionDerivedAttribute)) == true && property.PropertyType == field.FieldType)
                    continue;
                if (property?.GetMethod is not null && property.PropertyType == field.FieldType && members.Add(property))
                    yield return new(property.Name, property.PropertyType, property);
                else
                    yield return new(name, field.FieldType, null);
            }
        }
        foreach (var property in properties.Where(p => p.IsDefined(typeof(DefinitionMemberAttribute)) && members.Add(p)))
            yield return new(property.Name, property.PropertyType, property);
    }

    private static string FieldName(FieldInfo field) =>
        field.IsDefined(typeof(CompilerGeneratedAttribute)) && field.Name.StartsWith('<') && field.Name.EndsWith(">k__BackingField", StringComparison.Ordinal)
            ? field.Name[1..field.Name.IndexOf('>')]
            : field.Name.TrimStart('_');

    internal static DefinitionShape Bind(DefinitionSchema schema, Type type)
    {
        var members = StoredMembers(type).OrderBy(m => m.Name, StringComparer.Ordinal).ToArray();
        if (members.GroupBy(m => m.Name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } duplicate)
            throw DefinitionSchema.Error(type, $"stored member {duplicate.Key} is covered twice; give each value its own property");
        foreach (var member in members)
        {
            if (member.Property?.GetMethod is not { IsStatic: false } || member.Property.GetIndexParameters().Length != 0)
                throw DefinitionSchema.Error(type, $"stored member {member.Name} needs a readable property or a DefinitionDerived reason");
            if (!schema.Types.Contains(member.Type))
                throw DefinitionSchema.Error(type, $"member {member.Name} has unsupported type {member.Type}; use a definition value");
        }

        var constructors = type.GetConstructors(Instance);
        var marked = constructors.Where(c => c.IsDefined(typeof(DefinitionConstructorAttribute))).Cast<MethodBase>()
            .Concat(type.GetMethods(Static).Where(m => m.IsDefined(typeof(DefinitionConstructorAttribute))))
            .Concat(type.GetProperties(Static).Where(p => p.IsDefined(typeof(DefinitionConstructorAttribute))).Select(p => p.GetMethod!))
            .ToArray();
        IEnumerable<MethodBase> candidates = marked.Length > 0 ? marked : constructors.Where(c => !c.IsPrivate);
        var routes = candidates.Where(m => m is ConstructorInfo || m is MethodInfo { IsStatic: true } method && method.ReturnType == type)
            .Where(m => m.GetParameters() is not [var only] || only.ParameterType != type)
            .Select(m => Match(m, members)).OfType<Route>().ToArray();
        if (marked.Length > 1 || routes.Length > 1)
            throw DefinitionSchema.Error(type, "more than one construction path fits; mark exactly one with DefinitionConstructor");
        if (routes.Length == 0)
        {
            var missing = string.Join(", ", members.Where(m => !m.CanInitialize).Select(m => m.Name));
            throw DefinitionSchema.Error(type, $"no construction covers the stored members ({missing}); bind them to constructor parameters or init properties, or mark a factory with DefinitionConstructor");
        }
        return new(schema, type, [.. members], routes[0]);
    }

    private static Route? Match(MethodBase method, Member[] members)
    {
        var parameters = method.GetParameters();
        var bound = new int[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var name = parameter.GetCustomAttribute<DefinitionMemberAttribute>()?.Name ?? parameter.Name;
            bound[i] = Array.FindIndex(members, m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && (parameter.ParameterType.IsAssignableFrom(m.Type) || Nullable.GetUnderlyingType(parameter.ParameterType) == m.Type));
            if (bound[i] < 0 || Array.IndexOf(bound, bound[i], 0, i) >= 0)
                return null;
        }
        var initializers = Enumerable.Range(0, members.Length).Except(bound).ToArray();
        return initializers.All(i => members[i].CanInitialize) ? new(method, bound, initializers) : null;
    }
}
