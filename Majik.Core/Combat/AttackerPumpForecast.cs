using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Combat;

/// <summary>Projects mandatory per-attacker turn changes from public battlefield information.</summary>
public sealed class AttackerPumpForecast
{
    private readonly int _counted;
    private readonly int _power;
    private readonly int _toughness;
    private readonly Dictionary<Permanent, IReadOnlySet<CardSubtype>> _types = [];

    private AttackerPumpForecast(int counted, int power, int toughness)
    {
        _counted = counted;
        _power = power;
        _toughness = toughness;
    }

    public static AttackerPumpForecast? For(Player controller)
    {
        var counted = 0;
        var power = 0;
        var toughness = 0;
        var cards = controller.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i] is not Permanent permanent || permanent.Controller != controller) continue;
            var abilities = permanent.EffectiveAbilities;
            for (var j = 0; j < abilities.Count; j++)
            {
                if (abilities[j] is not TriggeredAbility { Definition: { } frame }
                    || AttackerPumpRow.PumpOf(frame) is not { } pump) continue;
                if (pump.Power is QuantityDef.OtherAttackingCreaturesSharingType) counted++;
                else power += pump.Power.Printed.GetValueOrDefault();
                toughness += pump.Toughness.Printed.GetValueOrDefault();
            }
        }
        return counted == 0 && power == 0 && toughness == 0 ? null : new(counted, power, toughness);
    }

    public Dictionary<Permanent, (int Damage, int Toughness)> Project(IReadOnlyList<Permanent> attackers)
    {
        var stats = new Dictionary<Permanent, (int, int)>(attackers.Count);
        foreach (var attacker in attackers)
        {
            var power = _power;
            if (_counted != 0)
            {
                var types = TypesOf(attacker);
                foreach (var peer in attackers)
                    if (peer != attacker && CreatureTypes.Share(types, TypesOf(peer)))
                        power += _counted;
            }
            var toughness = attacker.GetEffectiveToughness() + _toughness;
            var damage = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
                ? toughness : attacker.GetEffectivePower() + power;
            stats.Add(attacker, (Math.Max(0, damage), toughness));
        }
        return stats;
    }

    private IReadOnlySet<CardSubtype> TypesOf(Permanent creature)
    {
        if (!_types.TryGetValue(creature, out var types))
            _types.Add(creature, types = creature.GetEffectiveSubtypes());
        return types;
    }
}
