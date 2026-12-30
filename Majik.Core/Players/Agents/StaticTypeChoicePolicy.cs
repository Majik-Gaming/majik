using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Ranks the creature types for a choice that hurts, using only creatures on the battlefield and their current
/// subtypes: first the type that kills the most, then the one that shrinks the most, each less what it costs the chooser
/// when the penalty reaches their creatures too. A choice that helps is ranked by the chooser's own deck
/// (<see cref="CreatureTypes.Ranked"/>).</summary>
internal static class StaticTypeChoicePolicy
{
    internal static IReadOnlyList<string> RankedToHurt(Player chooser, IReadOnlyList<Player> players, bool hurtsOwnCreatures)
    {
        var counts = new Dictionary<CardSubtype, (int Swing, int Lethal)>();
        foreach (var player in ContextOpponents.Of(players, chooser)) Count(player, 1);
        if (hurtsOwnCreatures) Count(chooser, -1);
        return CreatureTypes.AllSubtypes.OrderByDescending(type => counts.GetValueOrDefault(type).Lethal)
            .ThenByDescending(type => counts.GetValueOrDefault(type).Swing).Select(SubtypeNames.Printed).ToArray();

        void Count(Player player, int value)
        {
            foreach (var card in player.Zones.Battlefield.CardsView)
            {
                if (card is not Permanent creature || !CurrentCharacteristics.IsCreatureOnBattlefield(creature)) continue;
                var lethal = IsLethal(creature) ? value : 0;
                foreach (var subtype in CurrentCharacteristics.Subtypes(creature))
                {
                    if (!CreatureTypes.IsCreatureType(subtype)) continue;
                    var score = counts.GetValueOrDefault(subtype);
                    counts[subtype] = (score.Swing + value, score.Lethal + lethal);
                }
            }
        }
    }

    private static bool IsLethal(Permanent creature)
    {
        var toughness = creature.GetEffectiveToughness();
        return toughness <= 1 || toughness <= creature.MarkedDamage + 1 && !creature.HasEffectiveKeyword("Indestructible");
    }
}
