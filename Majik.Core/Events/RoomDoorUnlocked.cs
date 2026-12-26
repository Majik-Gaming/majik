using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>Rule 709.5h–i. This door was unlocked, possibly fully unlocking the Room.</summary>
public sealed class RoomDoorUnlocked(Permanent room, int ordinal, bool fullyUnlocked) : GameEvent
{
    public Permanent Room { get; } = room;
    public int Ordinal { get; } = ordinal;
    public bool FullyUnlocked { get; } = fullyUnlocked;
}

/// <summary>Rule 510.2. One or more creatures of the same controller simultaneously dealt
/// combat damage to the same player, after redirection and prevention.</summary>
public sealed class CreaturesHitPlayer(Player controller, Player damaged, IReadOnlyList<Permanent> creatures) : GameEvent
{
    public Player Controller { get; } = controller;
    public Player Damaged { get; } = damaged;

    /// <summary>The creatures that dealt the damage, for "one or more creatures [that are so] deal
    /// combat damage to a player".</summary>
    public IReadOnlyList<Permanent> Creatures { get; } = creatures;

    /// <summary>The group event for a forecast of one damage step and one recipient (CR 510.2).</summary>
    public static CreaturesHitPlayer Preview(Player controller, Player damaged, IReadOnlyList<CombatDamageDealtEvent> hits) =>
        new(controller, damaged, [.. hits.Select(hit => hit.Source)])
        {
            Hits = [.. hits.Select(hit => new CreatureCombatHit(hit.Source.Ref, hit.Source.GetEffectiveSubtypes(), hit.Amount))],
        };

    /// <summary>The exact sources, effective subtypes and amounts when the damage was dealt.</summary>
    internal IReadOnlyList<CreatureCombatHit> Hits { get; init; } = [];
}

internal readonly record struct CreatureCombatHit(ObjectRef Source, IReadOnlySet<CardSubtype> Subtypes, int Amount);
