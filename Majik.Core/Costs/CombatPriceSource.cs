using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Costs;

/// <summary>CR 702.76a, 702.173a. The qualifying source as it dealt combat damage to a player.</summary>
internal readonly record struct CombatPriceSource(bool Commander, ImmutableArray<CardSubtype> CreatureTypes)
{
    internal bool Assassin => CreatureTypes.Contains(CardSubtype.Assassin);

    internal bool SharesCreatureType(ICard spell)
    {
        foreach (var type in CreatureTypes)
            if (CurrentCharacteristics.HasSubtype(spell, type)) return true;
        return false;
    }

    internal static CombatPriceSource? Of(object? source, DamageSourceInfo? info)
    {
        if (source is not Card card || info?.Controller is not { } controller) return null;
        var commander = controller.Game?.Commanders.IsCommander(card) == true;
        var types = info.LastKnown?.DamageCharacteristics is { } past
            ? past.Types.Contains(CardType.Creature) ? past.Subtypes : null
            : card is Permanent creature && creature.IsEffectivelyCreature() ? creature.GetEffectiveSubtypes() : null;
        if (!commander && types is not { Count: > 0 }) return null;
        return new CombatPriceSource(commander, types is null ? [] : [.. types.Where(SubtypeClasses.Creatures.Contains)]);
    }
}
