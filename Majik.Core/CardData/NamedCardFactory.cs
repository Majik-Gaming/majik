using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Players;

namespace Majik.Core.CardData;

/// <summary>
/// Convenience builder for the handful of cards tests construct without
/// hitting the DB. Produces typed Card subclasses with the minimum
/// ability set (basic lands get a tap-for-mana ability inline; other
/// cards are vanilla).
///
/// Production code paths go through <see cref="ScryfallCardFactory"/>
/// instead — that route runs the full data-driven binders against
/// real Scryfall rows.
///
/// ## Dispatch
///
/// The bulk of the dispatch table is generated at compile time by
/// <c>Majik.Core.SourceGen.NamedCardFactoryGenerator</c>, which scans
/// every class annotated with <see cref="CardNameAttribute"/>
/// and emits a partial <c>CreateGenerated</c> method on this class.
/// Adding a new named-card factory is therefore "drop a file with
/// <c>[CardName("...")]</c>" — no edits to this file required.
///
/// Basic lands and the vanilla test-only creatures remain inline because
/// they construct the runtime card from scratch (no Factory class) and
/// share an inline mana ability attached after construction.
/// </summary>
public static partial class NamedCardFactory
{
    private static Lazy<DefinitionCatalog>? _catalog;
    private static DefinitionCatalog Catalog =>
        (Volatile.Read(ref _catalog) ?? PublishCatalog()).Value;

    private static Lazy<DefinitionCatalog> PublishCatalog()
    {
        var catalog = new Lazy<DefinitionCatalog>(() => WithPack(DefinitionPack.OpenResource(
            CardDataResources.Assembly, CardDataResources.DefinitionPackName)));
        return Interlocked.CompareExchange(ref _catalog, catalog, null) ?? catalog;
    }

    internal static DefinitionCatalog WithPack(DefinitionPack pack, FrozenSet<string>? moved = null) =>
        new(pack, CompiledDefinitionOf, pack.Count == 0 ? [] : CompiledRegistrations(moved),
            CompiledDefinitionNames, GeneratedContextCardNames, moved);

    private static IEnumerable<(string Name, string Key, string Origin)> CompiledRegistrations(FrozenSet<string>? moved)
    {
        foreach (var name in CardNameAliases.Names)
            yield return (name, "", $"alias for '{CardNameAliases.Resolve(name)}'");
        // Each row is a length-prefixed name followed by a key, origin and namespace
        // terminated by NUL.
        for (var offset = 0; offset < CompiledReservations.Length;)
        {
            var colon = CompiledReservations.IndexOf(':', offset);
            var nameStart = colon + 1;
            var nameLength = int.Parse(CompiledReservations.AsSpan(offset, colon - offset), CultureInfo.InvariantCulture);
            var keyStart = nameStart + nameLength;
            var endOfKey = CompiledReservations.IndexOf('\0', keyStart);
            var endOfOrigin = CompiledReservations.IndexOf('\0', endOfKey + 1);
            var namespaceStart = endOfOrigin + 1;
            var endOfNamespace = CompiledReservations.IndexOf('\0', namespaceStart);
            offset = endOfNamespace + 1;
            var name = CompiledReservations.Substring(nameStart, nameLength);
            if (moved?.Contains(name) != true || !GeneratedCardInventory.IsGeneratedNamespace(
                    CompiledReservations.AsSpan(namespaceStart, endOfNamespace - namespaceStart)))
                yield return (name, CompiledReservations[keyStart..endOfKey], CompiledReservations[(endOfKey + 1)..endOfOrigin]);
        }
        foreach (var name in ImplementedCardNames.InlineFallbackNames)
            yield return (name, "", $"inline fallback for '{name}'");
        foreach (var name in GeneratedJsonCardNames)
            yield return (name, "", $"legacy JSON registration for '{name}'");
    }

    // Test setup can read compiled values without starting the process catalog.
    internal static CardDefinition? CompiledDeclaration(string name) => CompiledDefinitionOf(name);

    internal static void UseTestCatalog(DefinitionCatalog catalog)
    {
        if (Interlocked.CompareExchange(ref _catalog, new Lazy<DefinitionCatalog>(() => catalog), null) is not null)
            throw new InvalidOperationException("The process definition catalog has already been set.");
    }

    internal static ImmutableArray<string> PackedNames => Catalog.PackedNames;
    internal static IEnumerable<(string Name, string ClassKey)> PackedEntries => Catalog.PackedEntries;

    static partial void ResolveDefinition(string name, ref CardDefinition? result, ref bool handled)
    {
        result = Catalog.Find(name);
        handled = true;
    }

    static partial void BuildDeclaration(CardDefinition definition, string name, Player owner, CardBuildContext? ctx,
        ref ICard? built) => built = ctx is null
            ? DefinitionBuild.BuildDeclared(definition, name, owner)
            : DefinitionBuild.BuildDeclared(definition, name, ctx);

    static partial void AddPackedNames(bool includeContextFactories, ref string[] names) =>
        names = includeContextFactories ? Catalog.ContextNames : Catalog.DefinitionNames;

    /// <summary>A complete L5 definition. Legacy cards may carry their print without executable frames.</summary>
    public static CardDefinition? DefinitionOf(string name) =>
        DeclaredDefinitionOf(name) is { } authored ? EmbeddedCardRepository.Shared.GetByName(name)?.Print ?? authored : null;

    /// <summary>The authored definition registered for an exact printed name.</summary>
    internal static CardDefinition RequireDefinition(string name) =>
        DeclaredDefinitionOf(name)
        ?? throw new InvalidOperationException($"No card definition is registered for '{name}'.");

    /// <summary>Build a fresh card of the required type from its authored definition.</summary>
    internal static T BuildRequired<T>(string name, Player owner) where T : ICard
    {
        var definition = RequireDefinition(name);
        var card = DefinitionBuild.BuildDeclared(definition, name, owner);
        return card is T typed
            ? typed
            : throw new InvalidOperationException($"'{name}' builds a {card.GetType().Name}. Expected {typeof(T).Name}.");
    }

    // Also used directly for Saga back faces. Remember which overload actually supplied the rules.
    private sealed record FactoryBuild(string Key, bool WithEffects, bool WithContext = false, CardEntity? Row = null) : IPrintedCardBuild
    {
        public ICard Build(Player owner, Game.GameServices services) => WithContext
            ? TryCreate(Key, new CardBuildContext(owner, Row, services))!
            : Create(Key, owner, WithEffects ? services.Effects : null);
    }

    public static ICard Create(string name, Player owner)
        => Create(name, owner, effects: null);

    /// <summary>
    /// #3654 stage 1 — build <paramref name="name"/> through its factory's
    /// <c>Create(CardBuildContext)</c> entry point, against the game's live
    /// services. Returns null when the name's factory does not declare the
    /// entry point (the caller then takes its existing path).
    /// </summary>
    public static ICard? TryCreate(string name, CardBuildContext ctx)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name required", nameof(name));
        ArgumentNullException.ThrowIfNull(ctx);
        var card = CreateGeneratedWithContext(name, ctx);
        card?.SetOwner(ctx.Owner);
        if (card is Permanent { PrintedBuild: null } permanent)
            permanent.PrintedBuild = new FactoryBuild(name, WithEffects: false, WithContext: true, ctx.Entity);
        ConstructionAudit.Current?.RecordRoute(card, "context factory");
        return card;
    }

    /// <summary>Names whose factory declares <c>Create(CardBuildContext)</c>.</summary>
    public static IReadOnlyList<string> ContextEntryPointNames => DefinitionNames(includeContextFactories: true);

    /// <summary>
    /// Effects-aware dispatch. When <paramref name="effects"/> is supplied and
    /// the named factory exposes a <c>Create(Player, ContinuousEffectsService)</c>
    /// overload (lord / anthem / equipment / aura cards), the card is built
    /// through that overload so its continuous <c>LordStaticEffect</c> /
    /// <c>AttachedBoostEffect</c> is registered against the live per-game
    /// <see cref="Majik.Core.Effects.ContinuousEffectsService"/> (CR 613.7c).
    /// Cards without such an overload — and any call with a null
    /// <paramref name="effects"/> — fall back to the single-arg dispatch, which
    /// is behaviourally identical for them. This is the entry point the
    /// production <c>GameFacade</c> routed (instance-swap) build uses so static
    /// effects are no longer dropped in live matches.
    /// </summary>
    public static ICard Create(
        string name,
        Player owner,
        Majik.Core.Effects.ContinuousEffectsService? effects)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name required", nameof(name));
        if (owner == null) throw new ArgumentNullException(nameof(owner));

        // 0) Effects-aware dispatch — only for factories that expose a
        //    Create(Player, ContinuousEffectsService) overload. Returns null
        //    when the name has no such overload, so the single-arg path below
        //    takes over (identical result for non-static cards). Basic-land
        //    mana is reattached here for symmetry with the single-arg path
        //    (a manland factory's effects-aware overload could be dispatched
        //    through this general entrypoint, even though GameFacade's routed
        //    build skips lands).
        if (effects != null)
        {
            _ = Catalog;
            ICard? withEffects = CreateGeneratedWithEffects(name, owner, effects);
            if (withEffects != null)
            {
                withEffects.SetOwner(owner);
                if (BuiltCard.AsLand(withEffects) is not null && CurrentCharacteristics.HasSupertype(withEffects, CardSupertype.Basic))
                {
                    AttachBasicLandMana(withEffects, owner);
                }
                if (withEffects is Permanent { PrintedBuild: null } permanent)
                    permanent.PrintedBuild = new FactoryBuild(name, WithEffects: true);
                ConstructionAudit.Current?.RecordRoute(withEffects, "named factory");
                return withEffects;
            }
        }

        // 1) Compile-time-generated dispatch table — populated from
        //    [CardName] attributes on each *Factory class. Returns null
        //    when the name is not registered.
        ICard? card = CreateGenerated(name, owner);

        // 2) Inline fallbacks — basic lands (need a per-instance mana
        //    ability) and a few vanilla creatures the test suite leans
        //    on. Kept hand-maintained because they construct Card
        //    subclasses directly rather than dispatching to a *Factory.
        card ??= name switch
        {
            // Basic lands — given an inline mana ability so the simplest
            // tests don't need a fake repo just to pay {R}, etc.
            "Wastes" => new Land(name, [CardSupertype.Basic]),
            _ when BasicLandWords.Singular.TryGetValue(name, out var type) && name == type.ToString()
                => new Land(name, [CardSupertype.Basic], [type]),

            // A few common vanilla creatures the test suite relies on.
            // Grizzly Bears / Runeclaw Bear / Hill Giant ALSO have real
            // [CardName] factories (GrizzlyBearsFactory etc.), but they are
            // kept here AND in ImplementedCardNames.InlineFallbackNames on
            // purpose: that keeps HasRealFactory() returning false for them,
            // so GameFacade does NOT do its "instance swap" rebuild for these
            // shells (which would replace a directly-constructed test
            // Creature with a JSON-built one mid-cast). Same posture as the
            // merged HillGiantFactory PR — see that factory's doc comment.
            "Grizzly Bears"   => new Creature(name, "1G", 2, 2),
            "Runeclaw Bear"   => new Creature(name, "1G", 2, 2),
            "Hill Giant"      => new Creature(name, "3R", 3, 3),

            // 3) Unknown name — vanilla shell. Mirrors the historical
            //    behaviour of the original 317-arm switch.
            _ => new Card(name, ""),
        };

        card.SetOwner(owner);

        if (BuiltCard.AsLand(card) is not null && CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic))
        {
            AttachBasicLandMana(card, owner);
        }
        if (card is Permanent { PrintedBuild: null } single)
            single.PrintedBuild = new FactoryBuild(name, WithEffects: false);
        ConstructionAudit.Current?.RecordRoute(card, "named factory");
        return card;
    }

    private static void AttachBasicLandMana(ICard land, Player controller) =>
        OracleManaBinder.BindBasicLandMana(land, controller);
}
