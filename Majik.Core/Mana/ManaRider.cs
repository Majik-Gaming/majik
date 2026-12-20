using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Spells;
using Majik.Core.ValueObjects;

namespace Majik.Core.Mana;

/// <summary>
/// CR 106.6 — what happens when a unit of mana is spent: "that spell can't be
/// countered" (Cavern of Souls, Delighted Halfling, Boseiju, Who Shelters All),
/// "it gains haste until end of turn" (Arena of Glory). It is a field of the
/// unit (<see cref="ManaUnit.Rider"/>), set once by the ability that makes the
/// mana. A rider has an effect only when that unit pays: immediately, or
/// at the committed cast, as its printed words say (CR 106.6, 601.2i).
/// <para>A rider is to the spell's advantage: a payment spends mana whose
/// rider applies ahead of other mana (<see cref="ManaUnitSelection"/>).</para>
/// <para>A rider made by <see cref="WhenCast"/> is a delayed triggered ability
/// (CR 106.6a, 603.7a, "When that mana is spent to cast a creature spell …"): it
/// does nothing while the cost is being paid, and one triggers for each unit of
/// its mana spent once the spell is cast (<see cref="CastTrigger"/>). The unit
/// carries the rider, so it travels with the mana: the source may have left the
/// battlefield or changed controller before the mana is spent (CR 113.7a).</para>
/// </summary>
public sealed class ManaRider : IEquatable<ManaRider>
{
    private readonly Action<ICard?>? _whenSpent;
    private readonly Func<ISpell, bool>? _appliesTo;
    // The scope as the rider was given it, for Equals: two sources that print the same words have equal riders, so a
    // payment treats them alike (ManaPaymentResolver.GroupAlike). _appliesTo may wrap it and is then never equal.
    private readonly Delegate? _scope;
    private readonly Func<ISpell, DelayedTriggeredAbility>? _whenCast;
    private readonly CostSpellFilter? _spellFilter;
    private readonly Action<ISpell>? _asCast;

    /// <param name="description">The rider as printed, for logs and the debugger.</param>
    /// <param name="whenSpent">Runs when the unit is spent, with the card of
    /// the spell it was spent on (null: an ability or another cost).</param>
    /// <param name="appliesTo">The spells the rider does something for, when
    /// the mana has no restriction that already says so (Arena of Glory: a
    /// creature spell). Null: every spell the mana may be spent on.</param>
    public ManaRider(string description, Action<ICard?> whenSpent, Func<ICard, bool>? appliesTo = null)
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description must be non-empty.", nameof(description));
        Description = description;
        _whenSpent = whenSpent ?? throw new ArgumentNullException(nameof(whenSpent));
        _appliesTo = appliesTo is null ? null : spell => appliesTo(spell.Card);
        _scope = appliesTo;
    }

    private ManaRider(string description, Func<ISpell, bool> appliesTo, Func<ISpell, DelayedTriggeredAbility> whenCast)
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description must be non-empty.", nameof(description));
        Description = description;
        _appliesTo = appliesTo ?? throw new ArgumentNullException(nameof(appliesTo));
        _scope = appliesTo;
        _whenCast = whenCast ?? throw new ArgumentNullException(nameof(whenCast));
    }

    /// <summary>CR 106.6a, 603.7a — "When that mana is spent to cast <i>a spell</i>, <i>effect</i>": a delayed
    /// triggered ability that triggers for each unit of this mana spent on a spell <paramref name="appliesTo"/>
    /// says, and is put on the stack above the spell once it is cast.</summary>
    /// <param name="description">The rider as printed.</param>
    /// <param name="appliesTo">The spells it triggers for, read for the player casting them: the rider is wanted
    /// for these and for no other spell.</param>
    /// <param name="whenCast">Makes the ability for one such unit, for the spell it was spent on. Its source is
    /// the object that made the mana and its controller the player who spent it.</param>
    public static ManaRider WhenCast(string description, Func<ISpell, bool> appliesTo, Func<ISpell, DelayedTriggeredAbility> whenCast) =>
        new(description, appliesTo, whenCast);

    private ManaRider(string description, CostSpellFilter filter, Action<ISpell> asCast)
    {
        Description = description;
        _spellFilter = filter;
        _asCast = asCast;
    }

    /// <summary>CR 106.6, 601.2i. A nontriggered effect on the exact spell its unit paid for at commitment.</summary>
    internal static ManaRider AsCast(string description, CostSpellFilter filter, Action<ISpell> asCast) =>
        new(description, filter, asCast);

    /// <summary>The rider as printed.</summary>
    public string Description { get; }

    /// <summary>Whether the rider itself says which spells it does something
    /// for. One that does not must ride restricted mana, whose restriction
    /// says it.</summary>
    public bool HasScope => _appliesTo is not null || _spellFilter is not null;

    /// <summary>Whether the rider does something for <paramref name="spell"/>
    /// (null: the mana is not being spent on a spell, so it does nothing).</summary>
    public bool AppliesTo(ISpell? spell)
    {
        if (spell is null) return false;
        if (_spellFilter is null) return _appliesTo?.Invoke(spell) ?? true;
        IReadOnlySet<ManaColor>? colors = null;
        return _spellFilter.Matches(spell.Card, ref colors);
    }

    /// <summary>Whether this rider creates a delayed trigger of its paid spell.</summary>
    internal bool TriggersWhenCast => _whenCast is not null;

    /// <summary>Keep delayed triggers for the cast event, and lock in a nontriggered rider's match at payment.</summary>
    internal bool CarryFromSpend(ISpell spell) => TriggersWhenCast || (_asCast is not null && AppliesTo(spell));

    /// <summary>Apply the nontriggered rider selected at payment before the committed spell is announced.</summary>
    internal void ApplyAsCast(ISpell spell) => _asCast?.Invoke(spell);

    /// <summary>The unit carrying this rider was spent on
    /// <paramref name="spentOn"/> (null: not a spell).</summary>
    internal void Spent(ICard? spentOn) => _whenSpent?.Invoke(spentOn);

    /// <summary>CR 106.6a — the delayed trigger for one unit of this mana spent on <paramref name="spell"/>, which is
    /// now cast; null when it triggers nothing for that spell.</summary>
    internal DelayedTriggeredAbility? CastTrigger(ISpell spell) =>
        _whenCast is not null && AppliesTo(spell) ? _whenCast(spell) : null;

    /// <summary>CR 701.5b — "that spell can't be countered": the spell this
    /// mana paid for is marked as it is cast. The mana's restriction says which
    /// spells it pays for.</summary>
    public static ManaRider SpellCantBeCountered { get; } =
        new("that spell can't be countered", static spentOn =>
        {
            if (spentOn is Card card) card.MarkPendingCastUncounterable();
        });

    public bool Equals(ManaRider? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (Description == other.Description && _whenSpent == other._whenSpent && Equals(_scope, other._scope)
                && _whenCast == other._whenCast && _asCast == other._asCast && _spellFilter == other._spellFilter));

    public override bool Equals(object? obj) => Equals(obj as ManaRider);

    public override int GetHashCode() => HashCode.Combine(Description, _whenSpent, _scope, _whenCast, _asCast, _spellFilter);

    public override string ToString() => $"ManaRider(\"{Description}\")";
}
