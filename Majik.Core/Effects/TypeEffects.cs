using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>
/// CR 613.1d — the engine's type-changing effects, each a
/// <see cref="ContinuousEffectDef"/> (structural step 6.7, #4589): a method
/// names the objects (a selector) and the change to the type line (data). What
/// is added is added "in addition to its other types" (CR 205.1b). The
/// <see cref="Layer"/> given to the carrier is where the legacy service applies
/// it until the reads switch (step 6.10, #4592).
/// </summary>
public static class TypeEffects
{
    // ---- effects a spell or ability creates, on one object (CR 611.2) ----

    /// <summary>CR 205.1a. The permanent becomes <paramref name="type"/> and loses its other card types; a creature gets
    /// these creature types in place of its own. With no type it keeps its card types and only the creature types are
    /// replaced. <paramref name="keywords"/> are gained by the same effect.</summary>
    internal static DefinedEffect Becomes(
        Permanent target, CardType? type, IReadOnlyList<CardSubtype> subtypes, bool untilEndOfTurn,
        IReadOnlyList<string>? keywords = null)
    {
        LayerPart[] parts = type switch
        {
            null => [RemoveCreatureSubtypes(), new LayerPart.Type(TypeChange.Add(subtypes: subtypes))],
            CardType.Creature => [new LayerPart.Type(TypeChange.SetCreatureForm(subtypes[0])),
                .. subtypes.Skip(1).Select(more => new LayerPart.Type(TypeChange.Add(subtypes: [more])))],
            CardType.Enchantment => [EnchantmentForm.RemoveOtherTypes, new LayerPart.Type(TypeChange.Add(types: [CardType.Enchantment]))],
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
        if (keywords is { Count: > 0 }) parts = [.. parts, new LayerPart.Abilities(AbilityChange.AddKeywords([.. keywords]))];
        return new(OnOne(untilEndOfTurn, parts), Layer.Type, Required(target), fromItself: true, whileOnBattlefield: true);
    }

    // CR 205.1a, 205.3h. Apply to the types present at this timestamp, including types added since it woke.
    // Only enchantment subtypes can stay. Share the removal across changes of form.
    private static class EnchantmentForm
    {
        internal static readonly LayerPart.Type RemoveOtherTypes = new(TypeChange.Remove(
            types: Enum.GetValues<CardType>().Where(t => t is not (CardType.Enchantment or CardType.Instant or CardType.Sorcery)),
            subtypes: Enum.GetValues<CardSubtype>().Where(s => SubtypeClasses.PermanentType(s) is { } t && t != CardType.Enchantment)));
    }

    /// <summary>"It's a(n) [card type] in addition to its other types".</summary>
    public static DefinedEffect AddType(
        Permanent target, CardType type, bool untilEndOfTurn = false,
        ObjectTracking tracking = ObjectTracking.ThisObject) =>
        OnItself(target, TypeChange.Add(types: [type]), untilEndOfTurn, tracking);

    /// <summary>"It's a(n) [subtype] in addition to its other types".</summary>
    public static DefinedEffect AddSubtype(
        Permanent target, CardSubtype subtype, bool untilEndOfTurn = false,
        ObjectTracking tracking = ObjectTracking.ThisObject) =>
        new(OnOne(untilEndOfTurn, new LayerPart.Type(TypeChange.Add(subtypes: [subtype]))), Layer.Type,
            Required(target), whileOnBattlefield: true, tracking: tracking);

    /// <summary>An external effect adds a supertype to this battlefield object (CR 613.1d).</summary>
    internal static DefinedEffect AddSupertype(Permanent target, CardSupertype supertype) =>
        OnItself(target, TypeChange.Add(supertypes: [supertype]), untilEndOfTurn: false, ObjectTracking.ThisObject);

    /// <summary>"Except it isn't [supertype]" (CR 707.9b).</summary>
    public static DefinedEffect RemoveSupertype(
        Permanent target, CardSupertype supertype, ObjectTracking tracking = ObjectTracking.ThisObject) =>
        OnItself(target, TypeChange.Remove(supertypes: [supertype]), untilEndOfTurn: false, tracking);

    /// <summary>"Loses all creature types until end of turn" (CR 205.1a).</summary>
    public static DefinedEffect LoseAllCreatureTypesUntilEndOfTurn(Permanent target) =>
        new(OnOne(untilEndOfTurn: true, RemoveCreatureSubtypes()), Layer.Type,
            Required(target));

    /// <summary>"It's not a creature", with no duration: the object a returned
    /// card became stays so until it leaves (CR 611.2a, 400.7).</summary>
    public static DefinedEffect NotACreature(Permanent target) =>
        OnItself(target, TypeChange.Remove(types: [CardType.Creature]), untilEndOfTurn: false, ObjectTracking.ThisObject);

    /// <summary>
    /// "Becomes a [subtypes] [extra types] creature [with keywords]. It's still
    /// a land": the types in layer 4 and the keywords in layer 6 (CR 613.1d,
    /// 613.1f). Its power and toughness are another effect's (<see cref="PtEffects.AnimatedBasePt"/>).
    /// </summary>
    public static DefinedEffect Animation(
        Permanent target,
        IEnumerable<CardSubtype> subtypes,
        IReadOnlyList<string>? keywords = null,
        IEnumerable<CardType>? extraTypes = null,
        bool untilEndOfTurn = true,
        bool replaceCreatureSubtypes = false)
    {
        ArgumentNullException.ThrowIfNull(subtypes);
        // CR 205.1b. "[Subtype] artifact creature" replaces the creature types
        // while retaining its other card types and subtypes.
        var change = TypeChange.Add(types: [CardType.Creature, .. extraTypes ?? []], subtypes: subtypes);
        return Animated(target, change, keywords, untilEndOfTurn, replaceCreatureSubtypes);
    }

    // One list of every creature type for all these animations, not a copy at each resolution.
    private static readonly Lazy<TypeChange> EveryCreatureType = new(() =>
        TypeChange.Add(types: [CardType.Creature], subtypes: CreatureTypes.AllSubtypes));

    /// <summary>"Becomes a creature with all creature types until end of turn. It's still a land"
    /// (CR 205.3m, 205.1b): <see cref="Animation"/> with every creature type.</summary>
    internal static DefinedEffect AnimationOfEveryCreatureType(Permanent target, IReadOnlyList<string>? keywords) =>
        Animated(target, EveryCreatureType.Value, keywords, untilEndOfTurn: true, replaceCreatureSubtypes: false);

    private static readonly Lazy<TypeChange> CreatureSubtypesOnly = new(() =>
        TypeChange.Add(subtypes: CreatureTypes.AllSubtypes));

    // CR 205.3m, 613.1d: granting creature subtypes does not animate the object.
    internal static DefinedEffect GrantEveryCreatureTypeForTurn(Permanent target) =>
        OnItself(target, CreatureSubtypesOnly.Value, untilEndOfTurn: true, ObjectTracking.ThisObject);

    private static DefinedEffect Animated(Permanent target, TypeChange change, IReadOnlyList<string>? keywords,
        bool untilEndOfTurn, bool replaceCreatureSubtypes)
    {
        LayerPart[] parts = keywords is { Count: > 0 }
            ? [new LayerPart.Type(change), new LayerPart.Abilities(AbilityChange.AddKeywords([.. keywords]))]
            : [new LayerPart.Type(change)];
        if (replaceCreatureSubtypes)
            parts = [RemoveCreatureSubtypes(), .. parts];
        return new(OnOne(untilEndOfTurn, parts), Layer.Type, Required(target),
            fromItself: true, whileOnBattlefield: true);
    }

    /// <summary>
    /// Animates a land (earthbend, CR 701.59): it becomes a creature that's still
    /// a land (layer 4), with base power and toughness (7b) and optionally haste
    /// (6). Registers the effects on <paramref name="service"/>.
    /// </summary>
    public static void RegisterLandAnimation(
        ContinuousEffectsService service,
        Permanent target,
        CardSubtype? subtype,
        int basePower,
        int baseToughness,
        bool grantsHaste,
        bool expiresAtEndOfTurn = false)
    {
        ArgumentNullException.ThrowIfNull(service);
        service.Register(Animation(
            target, subtype is { } one ? [one] : [], untilEndOfTurn: expiresAtEndOfTurn));
        service.Register(PtEffects.AnimatedBasePt(target, basePower, baseToughness, expiresAtEndOfTurn));
        if (grantsHaste) service.Register(AbilityEffects.AnimatedKeyword(target, "Haste", expiresAtEndOfTurn));
    }

    // ---- static abilities of a permanent (CR 611.3) ----

    /// <summary>"[Permanents] are [subtype] in addition to their other types" (CR 305.7, 205.1b).</summary>
    public static DefinedStaticEffect AddSubtypeToPermanents(
        Permanent source, ObjectFilter filter, CardSubtype subtype) =>
        AddSubtypesToPermanents(source, filter, [subtype]);

    internal static DefinedStaticEffect AddSubtypesToPermanents(
        Permanent source, ObjectFilter filter, IEnumerable<CardSubtype> subtypes) =>
        Static(source, Selector.Permanents(filter), TypeChange.Add(subtypes: subtypes));

    /// <summary>"[Objects] are [supertype]" (CR 205.4b).</summary>
    public static DefinedStaticEffect GrantSupertype(Permanent source, Selector affects, CardSupertype supertype) =>
        Static(source, affects, TypeChange.Add(supertypes: [supertype]));

    /// <summary>The permanent's own static ability makes it <paramref name="supertype"/>.</summary>
    public static DefinedStaticEffect GrantSupertype(Permanent target, CardSupertype supertype) =>
        GrantSupertype(target, Selector.Source, supertype);

    /// <summary>"[Lands] are [basic land types]" (CR 305.7): the old land types go,
    /// and with them the abilities of the land's rules text.</summary>
    public static DefinedStaticEffect SetLandTypes(
        Permanent source, Selector affects, IEnumerable<CardSubtype> basicLandTypes)
    {
        ArgumentNullException.ThrowIfNull(basicLandTypes);
        return Static(source, affects, TypeChange.SetLandTypes(basicLandTypes.Order().ToArray()));
    }

    /// <summary>"As long as [condition], this isn't a creature".</summary>
    public static DefinedStaticEffect NotACreatureWhile(Permanent source, ObjectFilter condition) =>
        new(NoncreatureRule(condition), Layer.Type, Required(source));

    internal static ContinuousEffectDef NoncreatureRule(ObjectFilter condition) =>
        ContinuousEffectDef.Of(Selector.SourceMatching(condition), new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature])));

    // ---- the parts ----

    internal static ContinuousEffectDef AnimationRule(TypeChange change, string? keyword = null) =>
        keyword is null
            ? ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(change))
            : ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(change),
                new LayerPart.Abilities(AbilityChange.AddKeywords([keyword])));

    internal static void ApplyAnimation(ContinuousEffectDef definition, PermanentCharacteristics chars, Layer? layer = null)
    {
        foreach (var part in definition.Parts)
        {
            if (part is LayerPart.Type type && layer is null or Layer.Type) LiveDefinition.Apply(type.Change, chars);
            if (part is LayerPart.Abilities abilities && layer is null or Layer.Abilities)
                LiveDefinition.Apply(abilities.Change, chars);
        }
    }

    private static LayerPart.Type RemoveCreatureSubtypes() =>
        new(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes));

    private static Permanent Required(Permanent permanent) =>
        permanent ?? throw new ArgumentNullException(nameof(permanent));

    private static ContinuousEffectDef OnOne(bool untilEndOfTurn, params LayerPart[] parts) =>
        new(Selector.Source, [.. parts], untilEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite);

    private static DefinedEffect OnItself(
        Permanent target, TypeChange change, bool untilEndOfTurn, ObjectTracking tracking) =>
        new(OnOne(untilEndOfTurn, new LayerPart.Type(change)), Layer.Type, Required(target),
            fromItself: true, whileOnBattlefield: true, tracking: tracking);

    private static DefinedStaticEffect Static(Permanent source, Selector affects, TypeChange change) =>
        new(ContinuousEffectDef.Of(affects, new LayerPart.Type(change)), Layer.Type, Required(source));
}
