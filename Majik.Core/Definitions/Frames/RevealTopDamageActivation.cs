namespace Majik.Core.Definitions;

/// <summary>The targetless tap activation as its family reads it and the bots judge it, from its definition.</summary>
internal static class RevealTopDamageActivation
{
    internal static bool Matches(ActivatedAbilityDef frame) =>
        frame is
        {
            Costs: [CostDef.TapSelf], Targets.Count: 0, FlavorWord: null, ActivatedFrom: null,
            Boast: false, MaxSpeed: false, CostsLess: null,
        }
        && frame.Timing == TimingDef.AnyTime
        && DamageOf(frame.Effect) is not null;

    internal static EffectDef.DealDamage? DamageOf(EffectDef effect) => effect is EffectDef.RevealTopBatch
    {
        Then: EffectDef.Sequence
        {
            Steps:
            [
                EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed { Value: 1 }, CountedByDrawer: false },
                EffectDef.ChooseRandomOpponent
                {
                    Among: null, Otherwise: null,
                    Then: EffectDef.DealDamage
                    {
                        Recipient: Affected.ChosenPlayer, Amount: QuantityDef.RevealedTopMaxManaValue,
                        Dealer: null, Players: DamagedPlayers.None, TrampleExcessToController: false,
                    } damage,
                },
            ],
        } sequence,
    } && sequence.GetType() == typeof(EffectDef.Sequence)
        ? damage
        : null;
}
