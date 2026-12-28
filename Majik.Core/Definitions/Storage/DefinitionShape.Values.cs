using System.Collections.Immutable;
using System.Reflection;
using System.Text;

namespace Majik.Core.Definitions.Storage;

internal sealed partial class DefinitionShape
{
    private readonly DefinitionSchema _schema;
    private readonly object?[] _defaults;
    private readonly byte[][] _textNames;

    // A reflection object of a type keeps every member that was ever listed of it, about 10 KB for a record. So the
    // shape holds addresses, and the calls made from them only until the next collection: a card is read once.
    private readonly nint _route;
    private readonly nint[] _initializers;
    private readonly WeakReference<Calls> _calls;

    private sealed record Calls(ConstructorInvoker? Constructor, MethodInvoker? Factory, MethodInvoker[] Setters);

    private DefinitionShape(DefinitionSchema schema, Type type, ImmutableArray<Member> members, Route route)
    {
        _schema = schema;
        Type = type;
        // Only the writer takes values apart, and it uses the full schema.
        Members = schema.IsFull ? members : [.. members.Select(m => m with { Property = null })];
        Scalar = BindScalar();
        _textNames = members.Select(m => Encoding.UTF8.GetBytes(m.TextName)).ToArray();
        _defaults = route.Parameters.Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        _route = route.Method.MethodHandle.Value;
        _initializers = members.Skip(_defaults.Length).Select(m => m.Property!.SetMethod!.MethodHandle.Value).ToArray();
        _calls = new(MakeCalls());
    }

    private Calls CurrentCalls()
    {
        if (!_calls.TryGetTarget(out var calls))
            _calls.SetTarget(calls = MakeCalls());
        return calls;
    }

    private Calls MakeCalls()
    {
        var route = Method(_route);
        return new(route is ConstructorInfo constructor ? ConstructorInvoker.Create(constructor) : null,
            route is MethodInfo ? MethodInvoker.Create(route) : null,
            Array.ConvertAll(_initializers, setter => MethodInvoker.Create(Method(setter))));

        MethodBase Method(nint address) => MethodBase.GetMethodFromHandle(RuntimeMethodHandle.FromIntPtr(address), Type.TypeHandle)!;
    }

    internal Type Type { get; }
    internal string Tag => DefinitionSchema.Tag(Type);
    internal Member? Scalar { get; }

    /// <summary>The constructor's or factory's parameters in their order, then the init members in ordinal order.</summary>
    internal ImmutableArray<Member> Members { get; }

    internal object?[] TakeApart(object value)
    {
        if (!_schema.IsFull)
            throw DefinitionSchema.Error(Type, "a reader's schema takes no value apart; use the full one");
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

        var calls = CurrentCalls();
        var value = InvokeRoute(calls, parts.Take(_defaults.Length).ToArray());
        for (var i = _defaults.Length; i < Members.Length; i++)
        {
            var member = Members[i];
            if (member.IsRequired || explicitMembers?.Contains(member.Name) == true
                || !Equals(parts[i], member.Property!.GetValue(value)))
                calls.Setters[i - _defaults.Length].Invoke(value, parts[i]);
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

    // Offset + 1 marks a supplied member, even if its value is null. The envelope
    // supplies omitted card names, which are always required members.
    internal object Construct(Span<object?> parts, ReadOnlySpan<long> offsets)
    {
        for (var i = 0; i < _defaults.Length; i++)
            if (Members[i].Optional && (offsets.IsEmpty || offsets[i] == 0))
                parts[i] = _defaults[i];

        var calls = CurrentCalls();
        var result = InvokeRoute(calls, parts[.._defaults.Length]);
        if (result.GetType() != Type)
            _schema.CheckValue(Type, result);
        for (var i = _defaults.Length; i < Members.Length; i++)
            if (Members[i].IsRequired || !offsets.IsEmpty && offsets[i] != 0)
                calls.Setters[i - _defaults.Length].Invoke(result, parts[i]);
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

    private object Create(IReadOnlyList<object?> parts) => InvokeRoute(CurrentCalls(), parts.Take(_defaults.Length).ToArray());

    private object InvokeRoute(Calls calls, Span<object?> args) => calls.Constructor is { } constructor
        ? constructor.Invoke(args)
        : calls.Factory!.Invoke(null, args) ?? throw DefinitionSchema.Error(Type, "the definition factory returned null");
}
