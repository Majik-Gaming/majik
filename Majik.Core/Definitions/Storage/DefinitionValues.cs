using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Majik.Core.Definitions.Storage;

/// <summary>The built-in scalar and container shapes, including the default immutable array.</summary>
internal static class DefinitionValues
{
    internal static bool IsScalar(Type type) => type == typeof(string) || type == typeof(bool) || type == typeof(int)
        || type == typeof(long) || type == typeof(Guid) || type.IsEnum;

    internal static Type[]? Components(Type type)
    {
        if (!type.IsGenericType)
            return null;
        var generic = type.GetGenericTypeDefinition();
        if (generic == typeof(Seq<>) || generic == typeof(ImmutableArray<>) || generic == typeof(Nullable<>)
            || generic == typeof(ValueTuple<,>) || generic == typeof(ValueTuple<,,>) || generic == typeof(ImmutableHashSet<>) && type.GetGenericArguments()[0].IsEnum)
            return type.GetGenericArguments();
        return null;
    }

    // A default immutable array has no items object. Seq<T> treats default as empty.
    internal static object?[]? Items(Type type, object value)
    {
        if (value is ITuple tuple)
            return [.. Enumerable.Range(0, tuple.Length).Select(i => tuple[i])];
        if (type.GetGenericTypeDefinition() == typeof(ImmutableHashSet<>))
            return [.. ((IEnumerable)value).Cast<Enum>().Order()];
        if (type.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
            && (bool)type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(value)!)
            return null;
        return [.. ((IEnumerable)value).Cast<object?>()];
    }

    internal static object Collect(Type type, object?[]? items)
    {
        var kind = type.GetGenericTypeDefinition();
        if (kind == typeof(ValueTuple<,>) || kind == typeof(ValueTuple<,,>))
            return Activator.CreateInstance(type, items!)!;
        return typeof(DefinitionValues).GetMethod(nameof(CollectItems), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(type.GetGenericArguments())
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [kind, items], null)!;
    }

    private static object CollectItems<T>(Type kind, object?[]? items)
    {
        if (kind == typeof(ImmutableArray<>))
            return items is null ? default(ImmutableArray<T>) : items.Cast<T>().ToImmutableArray();
        if (kind == typeof(Seq<>))
            return new Seq<T>(items!.Cast<T>());
        if (kind == typeof(ImmutableHashSet<>))
            return items!.Cast<T>().ToImmutableHashSet();
        throw DefinitionSchema.Error(kind, "unsupported definition collection");
    }
}
