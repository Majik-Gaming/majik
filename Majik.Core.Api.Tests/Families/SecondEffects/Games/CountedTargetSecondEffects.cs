using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CountedTargetSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Battlefront — Whenever you attack^ put a +1/+1 counter on each of up to X target creatures you control^ where X is the number of opponents you attacked this turn.)";
    private const string Slot = "ability[0].Targets[0]";

    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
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
