using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;

namespace Majik.Core.Tests.CardText;

/// <summary>Walks stored record members, excluding derived and executable state.</summary>
internal static class StoredDefinitionRecords
{
    internal static IEnumerable<T> OfType<T>(CardDefinition definition) => Read(definition).OfType<T>();

    private static IEnumerable<object> Read(object? value)
    {
        if (value is null) yield break;
        var type = value.GetType();
        if (DefinitionValues.IsScalar(type)) yield break;
        yield return value;
        var children = DefinitionValues.Components(type) is not null
            ? DefinitionValues.Items(type, value) ?? []
            : DefinitionSchema.Shared.Get(type).TakeApart(value);
        foreach (var child in children)
            foreach (var record in Read(child))
                yield return record;
    }
}
