using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PayLifeOrEntersTappedSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("pay-life-or-enters-tapped", "source/entry replacement", "Abilities", ReadTime.Event),
            "Steam Vents", "family:pay-life-or-enters-tapped(2)", "ability[0]", new PayLifeOrEntersTappedDef(2),
            typeof(ShockLandEntryInAGameTests), nameof(ShockLandEntryInAGameTests.ATypeChangingEffectRemovesThePaymentAndTappedEntry),
            [2, "Magus of the Moon"], ["Magus of the Moon"]),
    ];
}
