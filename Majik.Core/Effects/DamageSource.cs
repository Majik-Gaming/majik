using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>
/// #3991 — CR 120.1 / 609.7: the source of damage dealt while a spell or
/// ability resolves. <see cref="Services.StackResolver"/> enters a scope for
/// the object it resolves and restores the previous one in a <c>finally</c>,
/// so a resolution nested inside an effect (a trigger resolved by an effect,
/// a copy) sees its own source and the outer one comes back afterwards. The
/// value is <see cref="AsyncLocal{T}"/>: it follows the resolution across
/// awaits, and a simulation clone resolving on its own flow sees only its own.
/// </summary>
public static class DamageSourceScope
{
    private static readonly AsyncLocal<object?> Resolving = new();

    /// <summary>The stack object resolving on this flow, or null.</summary>
    public static object? Current => Resolving.Value;

    /// <summary>Make <paramref name="stackObject"/> the resolving object until
    /// the returned handle is disposed; disposing restores the previous one.</summary>
    public static IDisposable Enter(object? stackObject)
    {
        var previous = Resolving.Value;
        Resolving.Value = stackObject;
        return new Restore(previous);
    }

    /// <summary>
    /// CR 120.1 / 609.7 — the source object of a stack object's damage: a
    /// spell's card, or an ability's source. The card object keeps its
    /// characteristics after it leaves its zone, so a source that has left
    /// (a creature sacrificed to pay for its own ability) is read as it last
    /// existed, apart from effects that ended when it left (CR 400.7).
    /// </summary>
    public static object? SourceOf(object? stackObject) => stackObject switch
    {
        null => null,
        Spells.ISpell spell => spell.Card,
        Abilities.IActivatedAbility activated => activated.Source,
        Abilities.ITriggeredAbility triggered => triggered.Source,
        _ => stackObject,
    };

    /// <summary>CR 400.7 — the object that source is for the stack object: the one it named as
    /// it was cast, activated or triggered. Null where it named none.</summary>
    internal static ObjectRef? ObjectOf(object? stackObject) => stackObject switch
    {
        Spells.Spell spell => spell.SourceObject,
        Abilities.ActivatedAbility activated => activated.SourceObject,
        Abilities.TriggeredAbility triggered => triggered.SourceObject,
        _ => null,
    };

    private sealed class Restore(object? previous) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Resolving.Value = previous;
        }
    }
}

/// <summary>
/// #3991 — what the rules read from a damage source, in one place: lifelink
/// (CR 702.15b), deathtouch (702.2b), infect (702.90b-c) and wither
/// (702.80a) apply to any damage the source deals, combat or not, and toxic
/// (702.164c) to its combat damage. All are read from the source as it is (or
/// last existed) when the damage is dealt.
/// </summary>
public sealed record DamageSourceInfo(
    object Source,
    Player? Controller,
    bool Lifelink,
    bool Deathtouch,
    bool MinusCountersToCreatures,
    bool PoisonToPlayers,
    int Toxic)
{
    /// <summary>
    /// CR 707.10, 109.5 — a resolving spell copy has its own controller even though it shares the card.
    /// An ability names the object that was its source. If that object left, use its controller as it left,
    /// even if the same card has returned under another player's control (CR 113.7a, 608.2h).
    /// </summary>
    internal static Player? ControllerOf(object? source)
    {
        var resolving = DamageSourceScope.Current;
        if (resolving is Spells.ISpell spell && ReferenceEquals(spell.Card, source)) return spell.Controller;
        if (source is Card card && DamageSourceScope.ObjectOf(resolving) is { } named
            && named.CardId == card.Ref.CardId && card.Memory?.Of(named) is { } departed)
            return departed.Controller ?? card.Owner;
        return (source as ICard)?.Controller ?? (source as ICard)?.Owner ?? source as Player;
    }

    public static DamageSourceInfo Of(object source)
    {
        var perm = source as Permanent;
        return new DamageSourceInfo(
            source,
            ControllerOf(source),
            perm is not null && CombatAbilities.HasLifelink(perm),
            perm is not null && CombatAbilities.HasDeathtouch(perm),
            CombatAbilities.DealsCreatureDamageAsMinusCounters(perm),
            CombatAbilities.DealsPlayerDamageAsPoison(perm),
            CombatAbilities.GetToxic(perm));
    }
}
