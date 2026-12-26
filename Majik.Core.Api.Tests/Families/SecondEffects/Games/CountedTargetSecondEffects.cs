using Majik.Core.CardData.Defined.Generated;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CountedTargetSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Battlefront — Whenever you attack^ put a +1/+1 counter on each of up to X target creatures you control^ where X is the number of opponents you attacked this turn.)";
    private const string Slot = "ability[0].Targets[0]";

    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            var target = ((TriggeredAbilityDef)MartokHeroOfTheEmpire.Definition.Faces[0].Abilities[0]).Targets[0];
            yield return Case("target", "zone identity", ReadTime.Resolve, Slot, target,
                nameof(CountedTargetCapInAGameTests.AChosenCreatureThatBlinksDoesNotGetCountersOrFreeATargetSlot),
                [4, false], ["Cloudshift", "Vorinclex, Monstrous Raider", "Grizzly Bears"]);
            foreach (var time in new[] { ReadTime.Offer, ReadTime.Resolve })
                yield return Case("target/HasCardType", "Types", time, Slot + ".Filter.Filter.A",
                    ((ZoneSelector)target.Filter).Filter, nameof(CountedTargetCapInAGameTests.AnAnimatedLandIsOfferedAndReceivesCounters),
                    [4], ["Mutavault", "Vorinclex, Monstrous Raider", "Grizzly Bears"]);
            yield return Case("target ceiling", "departed opponent", ReadTime.Offer, Slot + ".MaximumQuantity",
                new QuantityDef.OpponentsAttackedThisTurn(),
                nameof(CountedTargetCapInAGameTests.AThirdTargetIsRefusedAndTheAcceptedTargetsReplayAfterADefenderLeaves),
                [], ["Vorinclex, Monstrous Raider", "Grizzly Bears"]);
        }
    }

    private static SecondEffectGame Case(string role, string property, ReadTime time, string slot, object node,
        string method, object[] row, string[] helpers) =>
        new(new("triggered", role, property, time), CountedTargetCapInAGameTests.Martok, Citation, slot, node,
            typeof(CountedTargetCapInAGameTests), method, row, helpers);
}
