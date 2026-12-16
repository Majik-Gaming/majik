using System.Reflection;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

internal abstract class FieldValue
{
    internal abstract Type Type { get; }
    internal abstract object Create(FieldPosition position);

    internal static readonly FieldValueRegistry Registry = new(typeof(FieldValue).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && !type.ContainsGenericParameters && type.IsSubclassOf(typeof(FieldValue))));
}

internal abstract class FieldValue<T> : FieldValue where T : notnull
{
    internal sealed override Type Type => typeof(T);
    internal sealed override object Create(FieldPosition position) => Make(position);
    protected abstract T Make(FieldPosition position);
}

internal sealed record FieldPosition(TestGame Game, Permanent Card, Permanent Link)
{
    internal Player Other => Game.Carol;
}

internal sealed class FieldValueRegistry
{
    private readonly Dictionary<Type, FieldValue> _values = new();

    internal FieldValueRegistry(IEnumerable<Type> providers)
    {
        foreach (var type in providers)
        {
            var provider = (FieldValue)Activator.CreateInstance(type, nonPublic: true)!;
            if (_values.TryGetValue(provider.Type, out var previous))
                throw new InvalidOperationException(
                    $"{provider.Type.Name} has two field value makers: {previous.GetType().Name} and {type.Name}.");
            _values.Add(provider.Type, provider);
        }
    }

    private static readonly Dictionary<Type, Func<object?, object>> Scalars = new()
    {
        [typeof(bool)] = current => current is not true,
        [typeof(string)] = current => Equals(current, "copy guard") ? "other value" : "copy guard",
        [typeof(Guid)] = _ => Guid.NewGuid(),
    };

    internal bool Supports(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return _values.ContainsKey(type) || Scalars.ContainsKey(type) || type.IsEnum
            || type.IsPrimitive || type == typeof(decimal)
            || Parts(type) is { } parts && parts.All(Supports);
    }

    internal object Make(FieldInfo field, FieldPosition position, object? current = null) =>
        Supports(field.FieldType)
            ? Make(field.FieldType, position, current)
            : throw new InvalidOperationException(
                $"{CopyFields.Name(field)} needs a FieldValue<{field.FieldType.Name}> in Simulation/FieldValues.");

    private object Make(Type type, FieldPosition position, object? current = null)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (_values.TryGetValue(type, out var provider)) return provider.Create(position);
        if (Scalars.TryGetValue(type, out var scalar)) return scalar(current);
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type).Cast<object>().ToArray();
            var zero = Activator.CreateInstance(type);
            return values.FirstOrDefault(value => !value.Equals(current) && !value.Equals(zero))
                ?? values.First(value => !value.Equals(current));
        }
        if (type == typeof(IntPtr)) return current is IntPtr p && p == 47 ? (IntPtr)71 : (IntPtr)47;
        if (type == typeof(UIntPtr)) return current is UIntPtr u && u == 47 ? (UIntPtr)71 : (UIntPtr)47;
        if (type.IsPrimitive || type == typeof(decimal))
        {
            var value = Convert.ChangeType(47, type);
            return Equals(value, current) ? Convert.ChangeType(71, type) : value;
        }

        var parts = Parts(type)!;
        var items = parts.Select(part => Make(part, position)).ToArray();
        if (type.IsArray || type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var array = Array.CreateInstance(parts[0], 1);
            array.SetValue(items[0], 0);
            return array;
        }

        var definition = type.GetGenericTypeDefinition();
        if (definition == typeof(ValueTuple<,>) || definition == typeof(ValueTuple<,,>))
            return Activator.CreateInstance(type, items)!;
        if (definition == typeof(IReadOnlyDictionary<,>))
            type = typeof(Dictionary<,>).MakeGenericType(parts);

        var collection = Activator.CreateInstance(type)!;
        type.GetMethod("Add", parts)!.Invoke(collection, items);
        return collection;
    }

    private static Type[]? Parts(Type type)
    {
        if (type.IsArray && type.IsSZArray) return [type.GetElementType()!];
        if (!type.IsGenericType) return null;
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>) || definition == typeof(HashSet<>)
            || definition == typeof(Dictionary<,>) || definition == typeof(IReadOnlyDictionary<,>)
            || definition == typeof(IReadOnlyList<>) || definition == typeof(ValueTuple<,>)
            || definition == typeof(ValueTuple<,,>) ? type.GetGenericArguments() : null;
    }
}
