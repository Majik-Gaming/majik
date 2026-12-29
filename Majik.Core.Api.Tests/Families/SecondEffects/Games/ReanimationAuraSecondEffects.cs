using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ReanimationAuraSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("reanimation-aura", "operand/returned creature", "object incarnation", ReadTime.Resolve),
            "Animate Dead", "family:reanimation-aura(enchanted)", "ability[0].Effect", new EffectDef.ReanimateAndAttach(),
            typeof(ReanimationAuraCardGames), nameof(ReanimationAuraCardGames.EveryLinePlaysAtTwoAndFourSeats),
            ["Animate Dead"], ["Glorious Anthem"]),
    ];
}
