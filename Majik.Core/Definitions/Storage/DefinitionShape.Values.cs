using System.Collections.Immutable;
using System.Reflection;
using System.Text;

namespace Majik.Core.Definitions.Storage;

internal sealed partial class DefinitionShape
{
    private readonly DefinitionSchema _schema;
    private readonly object?[] _defaults;
    private readonly MethodInvoker[] _setters;
    private readonly ConstructorInvoker? _constructor;
    private readonly MethodInvoker? _factory;
    private readonly byte[][] _textNames;

    private DefinitionShape(DefinitionSchema schema, Type type, ImmutableArray<Member> members, Route route)
    {
        _schema = schema;
        Type = type;
        Members = members;
        Scalar = BindScalar();
        _textNames = members.Select(m => Encoding.UTF8.GetBytes(m.TextName)).ToArray();
        _defaults = route.Parameters.Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        _setters = members.Skip(_defaults.Length).Select(m => MethodInvoker.Create(m.Property!.SetMethod!)).ToArray();
        if (route.Method is ConstructorInfo constructor)
            _constructor = ConstructorInvoker.Create(constructor);
        else
            _factory = MethodInvoker.Create(route.Method);
    }

    internal Type Type { get; }
    internal string Tag => DefinitionSchema.Tag(Type);
    internal Member? Scalar { get; }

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
        for (var i = _defaults.Length; i < Members.Length; i++)
        {
            var member = Members[i];
            if (member.IsRequired || explicitMembers?.Contains(member.Name) == true
                || !Equals(parts[i], member.Property!.GetValue(value)))
                _setters[i - _defaults.Length].Invoke(value, parts[i]);
        }
        return value;
    }

    /// <summary>Constructs from supplied members, using each optional parameter or init property's own default.</summary>
    internal object Construct(IReadOnlyDictionary<string, object?> supplied)
    {
        var parts = new object?[Members.Length];
        Span<long> offsets = stackalloc long[Members.Length];
        offsets.Clear();
        foreach (var (name, value) in supplied)
        {
            var index = 0;
            while (index < Members.Length && Members[index].Name != name)
                index++;
            if (index == Members.Length)
                throw DefinitionSchema.Error(Type, $"unknown member {name}");
            _schema.CheckValue(Members[index].Type, value);
            parts[index] = value;
            offsets[index] = 1;
        }
        for (var i = 0; i < Members.Length; i++)
            if (offsets[i] == 0 && !Members[i].Optional)
                throw DefinitionSchema.Error(Type, $"missing member {Members[i].Name}");
        return Construct(parts, offsets);
    }

    // Offset + 1 marks a supplied member, even if its value is null. An omitted
    // card name is filled in by the envelope and can only be a required parameter.
    internal object Construct(Span<object?> parts, ReadOnlySpan<long> offsets)
    {
        for (var i = 0; i < _defaults.Length; i++)
            if (Members[i].Optional && (offsets.IsEmpty || offsets[i] == 0))
                parts[i] = _defaults[i];

        var result = InvokeRoute(parts[.._defaults.Length]);
        if (result.GetType() != Type)
            _schema.CheckValue(Type, result);
        for (var i = _defaults.Length; i < Members.Length; i++)
            if (Members[i].IsRequired || !offsets.IsEmpty && offsets[i] != 0)
                _setters[i - _defaults.Length].Invoke(result, parts[i]);
        return result;
    }

    /// <summary>Returns defaults for these constructor inputs. Required members have no entry.</summary>
    internal IReadOnlyDictionary<string, object?> Defaults(IReadOnlyList<object?> parts)
    {
        var defaults = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < _defaults.Length; i++)
        {
            if (!Members[i].Optional)
                continue;
            var omitted = parts.ToArray();
            omitted[i] = _defaults[i];
            try
            {
                var baseline = Create(omitted);
                defaults.Add(Members[i].Name, Members[i].Property!.GetValue(baseline));
            }
            catch (ArgumentException)
            {
                // The constructor requires this value in combination with the other supplied members.
            }
        }
        if (Members.Skip(_defaults.Length).Any(m => m.Optional))
        {
            var baseline = Create(parts);
            foreach (var member in Members.Skip(_defaults.Length).Where(m => m.Optional))
                defaults.Add(member.Name, member.Property!.GetValue(baseline));
        }
        return defaults;
    }

    private object Create(IReadOnlyList<object?> parts)
    {
        if (parts is object?[] array)
            return InvokeRoute(array.AsSpan(0, _defaults.Length));
        return InvokeRoute(parts.Take(_defaults.Length).ToArray());
    }

    private object InvokeRoute(Span<object?> args) => _constructor is { } constructor
        ? constructor.Invoke(args)
        : _factory!.Invoke(null, args) ?? throw DefinitionSchema.Error(Type, "the definition factory returned null");
}
