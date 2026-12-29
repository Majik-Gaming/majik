using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;

namespace Majik.Core.Mana;

/// <summary>
/// One mana (CR 106.1). A player's pool is a list of these
/// (<see cref="ManaPool"/>); nothing else records mana.
/// <para>CR 106.6: a restriction on how mana may be spent, an effect that
/// happens when it is spent, and how long it stays, belong to the mana an
/// ability or effect produced, so they are fields of the unit. Two units with
/// the same fields are interchangeable and compare equal.</para>
/// </summary>
/// <param name="Color">The mana's type (CR 106.1b): one of the five colours or
/// <see cref="ManaColor.Colorless"/>. Never <see cref="ManaColor.Generic"/>:
/// generic is a kind of cost, not a kind of mana.</param>
/// <param name="Source">The object that produced it (CR 106.3): the permanent
/// whose mana ability was activated, or the spell or permanent whose effect
/// added it. <c>default</c> for mana placed by a starting position.</param>
/// <param name="Restriction">"Spend this mana only …" (CR 106.6); null: none.</param>
/// <param name="Rider">What happens when this unit is spent (CR 106.6); null:
/// nothing.</param>
/// <param name="Lasts">When the unit empties if it is not spent (CR 500.5).</param>
public sealed record ManaUnit(
    ManaColor Color,
    ObjectRef Source,
    SpendRestriction? Restriction,
    ManaRider? Rider,
    ManaDuration Lasts)
{
    /// <summary>The mana's type (see the parameter).</summary>
    public ManaColor Color { get; } = Color == ManaColor.Generic
        ? throw new ArgumentException("Generic is a kind of cost, not a type of mana (CR 106.1b).", nameof(Color))
        : Color;

    /// <summary>CR 107.4h — a snow source produced it (CR 106.3), so it
    /// pays {S}. Recorded when the mana is produced.</summary>
    public bool Snow { get; init; }

    /// <summary>CR 106.3, 205.3 — the source was a Treasure when it produced
    /// this mana (CR 608.2h: a source that sacrificed itself is read as it last
    /// existed). Recorded when the mana is produced.</summary>
    public bool Treasure { get; init; }

    /// <summary>CR 106.6 — whether this unit may be spent on
    /// <paramref name="spend"/>.</summary>
    public bool CanSpendOn(ManaSpendContext spend) => spend.Permits(Restriction);

    /// <summary>Whether spending this unit on <paramref name="spell"/> (null:
    /// not a spell) does something for it.</summary>
    public bool RiderAppliesTo(Spells.ISpell? spell) => Rider is not null && Rider.AppliesTo(spell);

    /// <summary>CR 106.3, 107.4h, 205.4g — whether mana <paramref name="producer"/>
    /// makes is snow mana: it is a snow permanent, or a snow card (a spell that
    /// adds mana), or an ability of one.</summary>
    public static bool IsSnowSource(object? producer) => producer switch
    {
        Spells.Spell { IsCopy: true } copy => copy.CopiedSnowSource,
        Spells.Spell spell => IsSnowSource(spell.Card),
        Card card => CurrentCharacteristics.HasSupertype(card, CardSupertype.Snow),
        Abilities.IManaAbility ability => IsSnowSource(ability.Source),
        _ => false,
    };

    /// <summary>CR 400.7, 608.2h — read the source that actually made the mana.
    /// When that object has moved, neither the current card nor a later permanent
    /// it represents supplies the snow supertype.</summary>
    internal static bool IsSnowSource(object? producer, Majik.Core.Game.Game? game, ObjectRef source) => producer switch
    {
        Card card when card.Ref != source => WasSnow(card.Memory?.Of(source) ?? game?.LastKnown(source)),
        Abilities.IManaAbility ability => IsSnowSource(ability.Source, game, source),
        null => WasSnow(game?.LastKnown(source)),
        _ => IsSnowSource(producer),
    };

    private static bool WasSnow(ObjectSnapshot? last) =>
        last is { Zone: Zones.ZoneType.Battlefield, DamageCharacteristics: { } was }
        && was.Supertypes.Contains(CardSupertype.Snow);

    /// <summary>CR 106.3, 205.3, 613.1d — whether <paramref name="producer"/>
    /// is a Treasure as it makes mana now.</summary>
    public static bool IsTreasureSource(object? producer) => IsTreasureSource(producer, SourceOf(producer));

    /// <summary>CR 400.7, 608.2h — whether the object <paramref name="source"/>,
    /// which <paramref name="producer"/> belongs to, is a Treasure: read from it
    /// while it is that object on the battlefield, else from the last known
    /// information of that object (a Treasure sacrificed for its own mana).
    /// A later object of the same card is never read.</summary>
    internal static bool IsTreasureSource(object? producer, ObjectRef source) => producer switch
    {
        Permanent { Zone: Zones.ZoneType.Battlefield } permanent when permanent.Ref == source =>
            CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Treasure),
        Card card => WasTreasure(card.Memory?.Of(source)),
        Abilities.IManaAbility ability => IsTreasureSource(ability.Source, source),
        _ => false,
    };

    /// <summary>As <see cref="IsTreasureSource(object?, ObjectRef)"/>, where
    /// <paramref name="producer"/> is null once the object <paramref name="source"/>
    /// names is gone: its last known information answers.</summary>
    internal static bool IsTreasureSource(object? producer, Majik.Core.Game.Game? game, ObjectRef source) =>
        producer is not null ? IsTreasureSource(producer, source) : WasTreasure(game?.LastKnown(source));

    private static bool WasTreasure(ObjectSnapshot? last) =>
        last is { Zone: Zones.ZoneType.Battlefield, DamageCharacteristics: { } was }
        && was.Subtypes.Contains(CardSubtype.Treasure);

    /// <summary>CR 106.1b, 106.3 — the units an amount of produced mana is:
    /// one per coloured or colorless mana, each with the same source,
    /// restriction, rider, duration, snow and Treasure. A producer that writes its mana as a
    /// number (<c>{2}</c>) makes colorless mana: mana has no "generic" type.</summary>
    public static IReadOnlyList<ManaUnit> Of(
        ManaCost produced, ObjectRef source, ManaDuration lasts,
        SpendRestriction? restriction = null, ManaRider? rider = null, bool snow = false,
        bool treasure = false) => Of(produced, source, lasts, restriction, rider, snow, treasure, null, null);

    internal static IReadOnlyList<ManaUnit> Of(ManaCost produced, ObjectRef source, ManaDuration lasts,
        SpendRestriction? restriction, ManaRider? rider, bool snow, bool treasure, object? producer, Game.Game? game)
    {
        ArgumentNullException.ThrowIfNull(produced);
        restriction = restriction?.ForProduction(source, producer, game);
        var units = new List<ManaUnit>(produced.White + produced.Blue + produced.Black + produced.Red + produced.Green + produced.Generic);
        Add(ManaColor.White, produced.White);
        Add(ManaColor.Blue, produced.Blue);
        Add(ManaColor.Black, produced.Black);
        Add(ManaColor.Red, produced.Red);
        Add(ManaColor.Green, produced.Green);
        Add(ManaColor.Colorless, produced.Generic); // Generic includes the {C} symbols
        return units;

        void Add(ManaColor color, int count)
        {
            if (count <= 0) return;
            var unit = new ManaUnit(color, source, restriction, rider, lasts) { Snow = snow, Treasure = treasure };
            for (var i = 0; i < count; i++) units.Add(unit);
        }
    }

    /// <summary>The source of mana made by <paramref name="producer"/>: the
    /// card, the resolving spell copy, or the card a mana ability belongs to.
    /// <c>default</c> for a player's own effect in a starting position.</summary>
    public static ObjectRef SourceOf(object? producer) => producer switch
    {
        Spells.Spell { IsCopy: true } copy => ObjectRef.ForSpellCopy(copy.Id),
        Spells.Spell spell => spell.SourceObject ?? SourceOf(spell.Card),
        Card card => card.Ref,
        Abilities.IManaAbility ability => SourceOf(ability.Source),
        _ => default,
    };
}
