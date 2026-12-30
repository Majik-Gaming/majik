using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Rank linked static choices using only public creatures and their current subtypes.</summary>
internal static class StaticTypeChoicePolicy
{
    internal static IReadOnlyList<string> Ranked(Player chooser, IReadOnlyList<Player> players, bool againstOpponents,
        bool hurtsOwnCreatures)
    {
        var counts = new Dictionary<CardSubtype, (int Swing, int Lethal)>();
        var opponents = againstOpponents ? ContextOpponents.Of(players, chooser).ToHashSet() : [];
        foreach (var player in players)
        {
            var own = ReferenceEquals(player, chooser);
            if (!own && !opponents.Contains(player) || own && againstOpponents && !hurtsOwnCreatures) continue;
            foreach (var card in player.Zones.Battlefield.CardsView)
            {
                if (card is not Permanent creature || !CurrentCharacteristics.IsCreatureOnBattlefield(creature)) continue;
                var value = own && againstOpponents ? -1 : 1;
                var lethal = againstOpponents && IsLethal(creature) ? value : 0;
                foreach (var subtype in CurrentCharacteristics.Subtypes(creature))
                {
                    if (!CreatureTypes.IsCreatureType(subtype)) continue;
                    var score = counts.GetValueOrDefault(subtype);
                    counts[subtype] = (score.Swing + value, score.Lethal + lethal);
                }
            }
        }
        return CreatureTypes.AllSubtypes.OrderByDescending(type => counts.GetValueOrDefault(type).Lethal)
            .ThenByDescending(type => counts.GetValueOrDefault(type).Swing).Select(SubtypeNames.Printed).ToArray();
    }

    private static bool IsLethal(Permanent creature)
    {
        var toughness = creature.GetEffectiveToughness();
        return toughness <= 1 || toughness <= creature.MarkedDamage + 1 && !creature.HasEffectiveKeyword("Indestructible");
    }
}
