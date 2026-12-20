using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Simulation;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.105. Dethrone checks the attacked player's life only at declaration.</summary>
internal static class Dethrone
{
    internal const string Keyword = "Dethrone";

    internal static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored) =>
        new TriggeredAbility(source: source, controller: controller,
            condition: new EventTriggerCondition<CreatureAttacksEvent>((attack, _) =>
                ReferenceEquals(source, attack.Attacker) && AttacksLifeLeader(source, attack.DefendingPlayerOrPlaneswalker)),
            effects: [new Effect($"{source.Name}: Dethrone", resolution =>
                new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1)
                    .Resolve(new EffectContext(resolution, source)))],
            activeZones: [ZoneType.Battlefield],
            targets: null, interveningIf: null, targetRequests: null, activeWhen: null, modeRequest: null,
            damageDivision: null, optionalPrompt: null, interveningIfFor: null, targetRequestsFor: null, restored: restored)
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };

    internal static bool AttacksLifeLeader(Permanent attacker, object? attacked) =>
        attacked is Player { HasLost: false } defender
        && attacker.Controller is { Game: { } game } controller
        && game.AreOpponents(controller.Id, defender.Id)
        && defender.LifeTotal == game.Players.Where(player => !player.HasLost).Max(player => player.LifeTotal);
}
