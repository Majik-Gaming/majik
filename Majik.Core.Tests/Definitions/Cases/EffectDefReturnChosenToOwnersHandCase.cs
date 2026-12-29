using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnChosenToOwnersHandCase : RecordCase<EffectDef.ReturnChosenToOwnersHand>
{
    private static Affected.Each Yours => new(Selector.Permanents(ObjectFilter.Is(CardType.Creature)));

    protected override EffectDef.ReturnChosenToOwnersHand Make() => new(Yours);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ReturnChosenToOwnersHand(Yours, 2),
        new EffectDef.ReturnChosenToOwnersHand(Yours, 1, UpTo: true),
        Make() with { AskWhenForced = true },
    ];
}
