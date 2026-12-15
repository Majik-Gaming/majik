using System.Globalization;
using System.Reflection;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>Owns the reader's family, or exactly the explicit keys, under the reader's public issue.
/// An explicit issue and keys can also declare independent and historical assignments.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class CatalogOwnerAttribute : Attribute
{
    private const string PublicItem = "Majik-Gaming/majik#";
    private readonly Type? _reader;
    private readonly int _issue;
    private readonly string[] _keys;

    public CatalogOwnerAttribute(Type reader, params string[] keys) => (_reader, _keys) = (reader, keys);

    public CatalogOwnerAttribute(int issue, params string[] keys) => (_issue, _keys) = (issue, keys);

    private static readonly Lazy<AbilityCatalog.Owners> Declared = new(() => Discover(FamilyRegistry.LineFamilies,
        typeof(CatalogOwnerAttribute).Assembly.GetTypes()
            .Where(t => t.Namespace?.EndsWith(".Fixtures", StringComparison.Ordinal) != true)));

    internal static AbilityCatalog.Owners Current => Declared.Value;

    internal static AbilityCatalog.Owners Discover(IEnumerable<WholeLineFamily> readers, IEnumerable<Type> sources)
    {
        var registered = readers.ToDictionary(f => f.GetType());
        var owners = new AbilityCatalog.Owners();
        foreach (var source in sources.OrderBy(t => t.FullName, StringComparer.Ordinal))
        foreach (var declaration in source.GetCustomAttributes<CatalogOwnerAttribute>(inherit: false))
        {
            var origin = source.FullName!;
            var issue = declaration._issue;
            var keys = declaration._keys;
            if (declaration._reader is { } type)
            {
                if (!registered.TryGetValue(type, out var reader))
                    throw new InvalidOperationException($"{origin}: {type.Name} is not a registered whole-line reader.");
                if (reader.Info.Item is not { } item || !item.StartsWith(PublicItem, StringComparison.Ordinal)
                    || !int.TryParse(item.AsSpan(PublicItem.Length), NumberStyles.None, CultureInfo.InvariantCulture, out issue)
                    || issue <= 0)
                    throw new InvalidOperationException($"{origin}: {type.Name} needs a public engine item.");
                if (keys.Length == 0) keys = ["family:" + reader.Name];
            }
            if (keys.Length == 0) throw new InvalidOperationException($"{origin}: declare at least one owner key.");
            foreach (var key in keys) owners.Add(key, issue, origin);
        }
        return owners;
    }
}
