using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.175a–b. The entry trigger for one linked Offspring cost.</summary>
public static class OffspringAbility
{
    internal const string Keyword = "Offspring";

    /// <summary>The 1/1 power/toughness of an Offspring token copy (CR 702.175a).</summary>
    public const int TokenPower = 1;
    public const int TokenToughness = 1;

    /// <summary>
    /// Attach this printed instance's entry trigger and register it when a trigger manager is supplied.
    /// </summary>
    public static TriggeredAbility Attach(Permanent creature, TriggerManager? triggers, ManaCost cost, int instance = 0)
    {
        ArgumentNullException.ThrowIfNull(creature);
        ArgumentNullException.ThrowIfNull(cost);

        var payment = new OffspringPayment(creature.PrintedName, instance, cost);
        var trigger = Build(creature, creature.Controller ?? creature.Owner!, payment, restored: null);
        creature.AddPrintedOffspring(payment);
        creature.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);
        return trigger;
    }

    internal static TriggeredAbility Build(Permanent creature, Player controller,
        OffspringPayment payment, TriggerIdentity? restored) =>
        new(restored, creature, controller, Triggers.OnEnterBattlefieldSelf(creature),
            [new Effect($"{creature.Name}: Offspring — create a 1/1 token copy", async rc =>
            {
                var source = rc.Source ?? creature;
                await TokenFactory.CreateCopiesAsync(source, rc.You(source), rc,
                    except: new CopyExceptions(PowerToughness: (TokenPower, TokenToughness)),
                    sourceObject: rc.SourceObject).ConfigureAwait(false);
            })],
            activeZones: [ZoneType.Battlefield],
            // CR 603.4 and 702.175b. Both checks read the exact entrant, including its LKI.
            interveningIfFor: firing => firing.Source is Card source && source.PaidOffspringOn(firing.SourceObject, payment))
        {
            KeywordName = Keyword,
            Program = new TriggerProgram.OffspringProgram(payment),
        };
}
