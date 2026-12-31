using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private (long Generation, Dictionary<(Player Player, CardType Type), int>? Counts,
        Dictionary<Player, int>? LargestKinds, Dictionary<ObjectFilter.DeclarationBattlefieldCount, bool>? Battlefield)
        _declarationCounts;

    // Rules read the settled board (CR 613.11). Each participating seat is counted once per generation,
    // including when the same opponent controls several potential attack destinations (CR 508.5).
    private void RefreshDeclarationCounts()
    {
        if (_declarationCounts.Generation == _generation) return;
        _declarationCounts.Counts?.Clear();
        _declarationCounts.LargestKinds?.Clear();
        _declarationCounts.Battlefield?.Clear();
        _declarationCounts.Generation = _generation;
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
