using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private (long Generation, Dictionary<(Player Player, CardType Type), int>? Counts,
        Dictionary<Player, int>? LargestKinds, Dictionary<ObjectFilter.DeclarationBattlefieldCount, bool>? Battlefield,
        Dictionary<(Player You, ObjectFilter Matching, int Cap), int>? ControlledTypes)
        _declarationCounts;

    // Rules read the settled board (CR 613.11). Each participating seat is counted once per generation,
    // including when the same opponent controls several potential attack destinations (CR 508.5).
    private void RefreshDeclarationCounts()
    {
        if (_declarationCounts.Generation == _generation) return;
        _declarationCounts.Counts?.Clear();
        _declarationCounts.LargestKinds?.Clear();
        _declarationCounts.Battlefield?.Clear();
        _declarationCounts.ControlledTypes?.Clear();
        _declarationCounts.Generation = _generation;
    }

    // CR 109.5, 611.3a, 613.1d. A later layer can share a source-independent count of the
    // controller's settled type lines. An early or re-entered pass can see incomplete types.
    internal int CountControlledTypes(ObjectFilter matching, int cap, in LiveScope scope)
    {
        if (_readingTypeLayer || PassBelowTheResultIsRunning())
            return LiveDefinition.CountControlled(matching, cap, scope, out _);

        RefreshDeclarationCounts();
        var generation = _generation;
        var counts = _declarationCounts.ControlledTypes ??= [];
        var key = (scope.You!, matching, cap);
        if (counts.TryGetValue(key, out var count)) return count;

        count = LiveDefinition.CountControlled(matching, cap, scope, out _);
        if (generation == _generation && ReferenceEquals(_declarationCounts.ControlledTypes, counts))
            counts[key] = count;
        return count;
    }

    internal bool DeclarationBattlefieldMeets(ObjectFilter.DeclarationBattlefieldCount filter, in LiveScope scope)
    {
        RefreshDeclarationCounts();
        var answers = _declarationCounts.Battlefield ??= [];
        if (!answers.TryGetValue(filter, out var met))
        {
            met = LiveDefinition.BattlefieldMeets(filter, scope);
            answers[filter] = met;
        }
        return met;
    }

    internal int DeclarationCount(Player player, CardType type)
    {
        RefreshDeclarationCounts();
        var counts = _declarationCounts.Counts ??= [];
        if (counts.TryGetValue((player, type), out var known)) return known;
        var total = 0;
        var cards = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
            if (cards[i] is Permanent { IsPresentOnBattlefield: true } permanent
                && LiveRead.HasType(permanent, type)) total++;
        counts[(player, type)] = total;
        return total;
    }

    internal bool TiedForMostPermanents(Player player, CardType type)
    {
        var total = DeclarationCount(player, type);
        var seated = player.Game?.Players ?? PlayersProvider?.Invoke();
        if (seated is null) return true;
        foreach (var other in seated)
            if (other != player && other.IsInGame && DeclarationCount(other, type) > total) return false;
        return true;
    }

    internal bool ControlsCreaturesOfOneType(Player player, int minimum)
    {
        RefreshDeclarationCounts();
        var largestKinds = _declarationCounts.LargestKinds ??= [];
        if (largestKinds.TryGetValue(player, out var known)) return known >= minimum;
        Dictionary<CardSubtype, int> byType = [];
        var most = 0;
        var cards = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i] is not Permanent { IsPresentOnBattlefield: true } creature || !creature.IsEffectivelyCreature())
                continue;
            // The settled subtype list includes changeling and reflects later type-changing effects (CR 613.1d).
            foreach (var subtype in CurrentCharacteristics.Subtypes(creature))
                if (CreatureTypes.IsCreatureType(subtype))
                {
                    var count = byType.GetValueOrDefault(subtype) + 1;
                    byType[subtype] = count;
                    most = Math.Max(most, count);
                }
        }
        largestKinds[player] = most;
        return most >= minimum;
    }
}
