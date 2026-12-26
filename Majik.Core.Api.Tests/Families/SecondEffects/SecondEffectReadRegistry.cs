using System.Collections.Frozen;
using System.Reflection;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal enum ReadFlow { Children, Stop }

internal abstract class SecondEffectRead(Type record)
{
    internal Type Record { get; } = record;

    internal abstract ReadFlow Read(object node, ref ReadContext read);
}

internal abstract class SecondEffectRead<T> : SecondEffectRead
{
    protected SecondEffectRead() : base(typeof(T)) { }

    // Private record types can be identified through their public singleton.
    protected SecondEffectRead(T example, string recordName) : base(example!.GetType())
    {
        if (Record.DeclaringType != typeof(T) || Record.Name != recordName)
            throw new InvalidOperationException($"{typeof(T).FullName}+{recordName}: the singleton has type {Record.FullName}");
    }

    internal sealed override ReadFlow Read(object node, ref ReadContext read) => Read((T)node, ref read);

    internal abstract ReadFlow Read(T node, ref ReadContext read);
}

internal static class SecondEffectReadRegistry
{
    internal static IReadOnlyDictionary<Type, SecondEffectRead> All { get; } = BuildIndex(
        typeof(SecondEffectReadRegistry).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(SecondEffectRead)))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (SecondEffectRead)Activator.CreateInstance(type, nonPublic: true)!),
        typeof(IDefinitionData).Assembly);

    internal static IReadOnlyDictionary<Type, SecondEffectRead> BuildIndex(IEnumerable<SecondEffectRead> declarations, Assembly engine)
    {
        var readers = new Dictionary<Type, SecondEffectRead>();
        foreach (var declaration in declarations)
        {
            var record = declaration.Record;
            if (record.Assembly != engine || record.IsAbstract || record.IsInterface || record.ContainsGenericParameters)
                throw new InvalidOperationException($"{declaration.GetType().Name}: {record.FullName} is not a concrete engine type");
            if (!readers.TryAdd(record, declaration))
                throw new InvalidOperationException($"{record.FullName}: two second-effect readers: "
                    + $"{readers[record].GetType().Name} and {declaration.GetType().Name}");
        }
        return readers.ToFrozenDictionary();
    }
}
