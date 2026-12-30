using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Whether a noun of a count ("an untapped land", "a Mountain") can name a creature of this board. Only creatures attack
/// (CR 508.1a), so an attack taps no other permanent and combat damage takes no other one away.
/// <para>A noun without a card type or a land type, and a turn that can make creatures, count as ones that can.</para></summary>
internal sealed class CombatantNouns(ContinuousEffectsService effects, IReadOnlyList<Player> players, bool turnChanges)
{
    private const CharacteristicSet TypeLine = CharacteristicSet.Types | CharacteristicSet.Subtypes;

    private HashSet<CardType>? _types;

    internal bool CanName(ObjectFilter noun) => noun switch
    {
        ObjectFilter.And(var a, var b) => CanName(a) && CanName(b),
        ObjectFilter.Or(var a, var b) => CanName(a) || CanName(b),
        ObjectFilter.HasCardType(var type) => Types.Contains(type),
        // CR 205.3d. Only a land has a land type.
        ObjectFilter.HasCardSubtype(var subtype) when LandSubtypes.All.Contains(subtype) => Types.Contains(CardType.Land),
        _ => true,
    };

    private HashSet<CardType> Types => _types ??= Read();

    private HashSet<CardType> Read()
    {
        // CR 611.3a. An ability that asks whose turn it is can animate a permanent once the forecast turn begins.
        if (turnChanges && effects.RegisteredEffects.Any(effect =>
                effect is IDefinedEffect { Def.Parts: var parts } && parts.Any(part => (part.Changes & TypeLine) != 0)))
            return [.. Enum.GetValues<CardType>()];
        var types = new HashSet<CardType>();
        foreach (var player in players)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent { IsPresentOnBattlefield: true } permanent && permanent.IsEffectivelyCreature())
                    types.UnionWith(effects.EffectiveTypes(permanent));
        return types;
    }
}
