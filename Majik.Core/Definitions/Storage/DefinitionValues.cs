using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Majik.Core.Definitions.Storage;

/// <summary>The built-in scalar and container shapes, including the default immutable array.</summary>
internal static class DefinitionValues
{
    private static readonly ConditionalWeakTable<Type, Collection> Collections = new();
    private static readonly ConditionalWeakTable<Type, EnumSymbols> Symbols = new();

    internal static bool IsScalar(Type type) => type == typeof(string) || type == typeof(bool) || type == typeof(int)
        || type == typeof(long) || type == typeof(Guid) || type.IsEnum;

    internal static Type[]? Components(Type type) => CollectionOf(type)?.Components;

    internal static Collection? CollectionOf(Type type) => type.IsGenericType
        ? Collections.GetValue(type, static t => new(t)) is { Collector: not null } collection ? collection : null
        : null;

    internal sealed class Collection
    {
        internal Type[] Components { get; }
        internal bool IsSet { get; }
        internal bool IsArray { get; }
        internal Func<List<object?>?, object>? Collector { get; }

        internal Collection(Type type)
        {
            var kind = type.GetGenericTypeDefinition();
            Components = type.GetGenericArguments();
            IsSet = kind == typeof(ImmutableHashSet<>) && Components[0].IsEnum;
            IsArray = kind == typeof(ImmutableArray<>);
            if (kind == typeof(ValueTuple<,>) || kind == typeof(ValueTuple<,,>))
            {
                var constructor = ConstructorInvoker.Create(type.GetConstructor(Components)!);
                Collector = items => constructor.Invoke(CollectionsMarshal.AsSpan(items));
            }
            else if (kind == typeof(Nullable<>))
                Collector = _ => throw DefinitionSchema.Error(type, "unsupported definition collection");
            else if (IsSet || IsArray || kind == typeof(Seq<>))
            {
                var method = IsSet ? nameof(CollectSet) : IsArray ? nameof(CollectArray) : nameof(CollectSequence);
                Collector = typeof(DefinitionValues).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
                    .MakeGenericMethod(Components).CreateDelegate<Func<List<object?>?, object>>();
            }
        }

        internal object Collect(List<object?>? items) => Collector!(items);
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

    internal static object Collect(Type type, object?[]? items) =>
        CollectionOf(type)!.Collect(items is null ? null : new List<object?>(items));

    private static ImmutableArray<T> CollectItems<T>(List<object?> items)
    {
        if (items.Count == 0)
            return ImmutableArray<T>.Empty;
        var values = new T[items.Count];
        for (var i = 0; i < items.Count; i++)
            values[i] = (T)items[i]!;
        return ImmutableCollectionsMarshal.AsImmutableArray(values);
    }

    private static object CollectArray<T>(List<object?>? items) =>
        items is null ? default(ImmutableArray<T>) : CollectItems<T>(items);

    private static object CollectSequence<T>(List<object?>? items) => new Seq<T>(CollectItems<T>(items!));

    private static object CollectSet<T>(List<object?>? items)
    {
        var set = ImmutableHashSet.CreateBuilder<T>();
        foreach (var item in items!)
            set.Add((T)item!);
        return set.ToImmutable();
    }

    internal static EnumSymbols EnumOf(Type type) => Symbols.GetValue(type, static t => new(t));

    internal sealed class EnumSymbols
    {
        internal sealed record Symbol(string Name, byte[] Utf8Name, object Value);
        private readonly Symbol[] _names;
        internal bool Flags { get; }

        internal EnumSymbols(Type type)
        {
            Flags = type.IsDefined(typeof(FlagsAttribute), false);
            _names = Enum.GetNames(type).Select(name => new Symbol(name, Encoding.UTF8.GetBytes(name), Enum.Parse(type, name))).ToArray();
            Array.Sort(_names, static (a, b) => a.Utf8Name.AsSpan().SequenceCompareTo(b.Utf8Name));
        }

        internal Symbol? Find(ref Utf8JsonReader reader)
        {
            if (reader.ValueIsEscaped)
            {
                foreach (var name in _names)
                    if (reader.ValueTextEquals(name.Utf8Name))
                        return name;
                return null;
            }
            var low = 0;
            var high = _names.Length - 1;
            while (low <= high)
            {
                var i = low + (high - low) / 2;
                var name = _names[i];
                var order = reader.ValueSpan.SequenceCompareTo(name.Utf8Name);
                if (order == 0)
                    return name;
                if (order < 0)
                    high = i - 1;
                else
                    low = i + 1;
            }
            return null;
        }
    }
}
