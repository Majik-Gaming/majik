using System.Collections.Immutable;
using System.Reflection;

namespace Majik.Core.Definitions.Storage;

internal sealed partial class DefinitionShape
{
    private readonly DefinitionSchema _schema;
    private readonly Route _route;

    private DefinitionShape(DefinitionSchema schema, Type type, ImmutableArray<Member> members, Route route)
    {
        _schema = schema;
        Type = type;
        Members = members;
        _route = route;
    }

    internal Type Type { get; }
    internal string Tag => DefinitionSchema.Tag(Type);

    /// <summary>The constructor's or factory's parameters in their order, then the init members in ordinal order.</summary>
    internal ImmutableArray<Member> Members { get; }

    internal object?[] TakeApart(object value)
    {
        if (value.GetType() != Type)
            throw DefinitionSchema.Error(Type, $"expected this exact shape, got {value.GetType().FullName}");
        return [.. Members.Select(m => m.Property!.GetValue(value))];
    }

    /// <summary>Reconstructs a value. Explicit init members run even when their value equals the constructor's default.</summary>
    internal object Construct(IReadOnlyList<object?> parts, IReadOnlySet<string>? explicitMembers = null)
    {
        if (parts.Count != Members.Length)
            throw DefinitionSchema.Error(Type, $"expected {Members.Length} members, got {parts.Count}");
        for (var i = 0; i < parts.Count; i++)
            _schema.CheckValue(Members[i].Type, parts[i]);

        var value = Create(parts);
        foreach (var index in _route.Initializers)
        {
            var member = Members[index];
            if (member.IsRequired || explicitMembers?.Contains(member.Name) == true
                || !Equals(parts[index], member.Property!.GetValue(value)))
                member.Property!.SetMethod!.Invoke(value, Invoke, null, [parts[index]], null);
        }
        return value;
    }

    /// <summary>Constructs from supplied members, using each optional parameter or init property's own default.</summary>
    internal object Construct(IReadOnlyDictionary<string, object?> supplied)
    {
        foreach (var (name, value) in supplied)
        {
            var member = Members.FirstOrDefault(m => m.Name == name)
                ?? throw DefinitionSchema.Error(Type, $"unknown member {name}");
            _schema.CheckValue(member.Type, value);
        }

        var parameters = _route.Method.GetParameters();
        var args = new object?[parameters.Length];
        for (var i = 0; i < args.Length; i++)
        {
            var member = Members[_route.ParameterMembers[i]];
            if (!supplied.TryGetValue(member.Name, out args[i]))
                args[i] = parameters[i].HasDefaultValue ? parameters[i].DefaultValue
                    : throw DefinitionSchema.Error(Type, $"missing member {member.Name}");
        }

        var result = InvokeRoute(args);
        foreach (var i in _route.Initializers)
        {
            var member = Members[i];
            if (supplied.TryGetValue(member.Name, out var value))
                member.Property!.SetMethod!.Invoke(result, Invoke, null, [value], null);
            else if (member.IsRequired)
                throw DefinitionSchema.Error(Type, $"missing member {member.Name}");
        }
        return result;
    }

    /// <summary>Returns defaults for these constructor inputs. Required members have no entry.</summary>
    internal IReadOnlyDictionary<string, object?> Defaults(IReadOnlyList<object?> parts)
    {
        var defaults = new Dictionary<string, object?>(StringComparer.Ordinal);
        var parameters = _route.Method.GetParameters();
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (!parameter.HasDefaultValue)
                continue;
            var index = _route.ParameterMembers[i];
            var omitted = parts.ToArray();
            // Reflection uses null for an optional struct parameter with a C# default expression.
            omitted[index] = parameter.DefaultValue;
            try
            {
                var baseline = Create(omitted);
                defaults.Add(Members[index].Name, Members[index].Property!.GetValue(baseline));
            }
            catch (ArgumentException)
            {
                // The constructor requires this value in combination with the other supplied members.
            }
        }
        if (_route.Initializers.Any(i => !Members[i].IsRequired))
        {
            var baseline = Create(parts);
            foreach (var i in _route.Initializers.Where(i => !Members[i].IsRequired))
                defaults.Add(Members[i].Name, Members[i].Property!.GetValue(baseline));
        }
        return defaults;
    }

    private object Create(IReadOnlyList<object?> parts) =>
        InvokeRoute([.. _route.ParameterMembers.Select(i => parts[i])]);

    private object InvokeRoute(object?[] args) => _route.Method is ConstructorInfo constructor
        ? constructor.Invoke(Invoke, null, args, null)
        : _route.Method.Invoke(null, Invoke, null, args, null)
            ?? throw DefinitionSchema.Error(Type, "the definition factory returned null");
}
