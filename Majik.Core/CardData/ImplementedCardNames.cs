using System.Collections.Immutable;

namespace Majik.Core.CardData;

/// <summary>
/// Single source of truth for the set of printed card names the engine
/// actually implements. A name counts as implemented when either:
///
/// <list type="number">
/// <item>a class in <c>Majik.Core</c> carries a <see cref="CardNameAttribute"/>
/// for it (the bulk of the dispatch table — these are wired in by
/// <c>Majik.Core.SourceGen.NamedCardFactoryGenerator</c>),</item>
/// <item>the definition pack supplies it, or</item>
/// <item>a legacy JSON card definition registers it.</item>
/// </list>
///
/// This set is computed once and cached. It is the
/// authority for <c>IsImplemented</c> at runtime: <see cref="EmbeddedCardRepository"/>
/// computes the flag from this set when it loads the embedded seed;
/// <c>modern-cards.json.gz</c> stores no such flag.
///
/// Decoupling the flag from the binary seed is deliberate: a card PR that
/// only adds a <c>[CardName]</c> factory no longer has to regenerate the
/// gzipped seed, which would otherwise make every such PR conflict with
/// every other one (the binary "conflict treadmill").
/// </summary>
public static class ImplementedCardNames
{
    private static readonly Lazy<ImmutableHashSet<string>> _all =
        new(Compute, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The implemented-name set, computed once and cached.
    /// Case-sensitive (<see cref="StringComparer.Ordinal"/>) to match how
    /// the dispatch table and the seed's <c>Name</c> column are keyed.</summary>
    public static ImmutableHashSet<string> All => _all.Value;

    /// <summary>
    /// Names eligible for registered construction. A factory can carry abilities
    /// the binder chain does not synthesize.
    /// </summary>
    public static ImmutableHashSet<string> FactoryBackedNames => All;

    /// <summary>True when <paramref name="name"/> is backed by a
    /// <c>[CardName]</c> factory or a registered definition.</summary>
    public static bool Contains(string name) =>
        !string.IsNullOrEmpty(name) && _all.Value.Contains(name);

    /// <summary>True when the card has a registered construction route.</summary>
    public static bool HasRealFactory(string name) => Contains(name);

    private static ImmutableHashSet<string> Compute()
    {
        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);

        builder.UnionWith(GeneratedCardInventory.RegisteredNames());

        // Fileless JSON cards (PLAN 03 Slice 3) — names dispatched straight
        // from CardData/Cards/*.json with no [CardName] wrapper class. The
        // source generator emits them into NamedCardFactory.GeneratedJsonCardNames;
        // folding them in here keeps the implemented-name set unchanged when a
        // wrapper is deleted in favour of its generated arm.
        foreach (var jsonName in Majik.Core.CardData.NamedCardFactory.GeneratedJsonCardNames)
        {
            if (!string.IsNullOrWhiteSpace(jsonName))
                builder.Add(jsonName);
        }

        return builder.ToImmutable();
    }
}
