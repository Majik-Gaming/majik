using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnFromGraveyardCase : RecordCase<EffectDef.ReturnFromGraveyard>
{
    protected override EffectDef.ReturnFromGraveyard Make() => new(new Affected.Target(0), new ReturnTo.Hand());

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Hand()) { MayReturn = true },
        new EffectDef.ReturnFromGraveyard(new Affected.Target(1), new ReturnTo.Hand()),
        new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Battlefield()),
        new EffectDef.ReturnFromGraveyard(new Affected.YourGraveyardCards(!ObjectFilter.Is(CardType.Land)),
            new ReturnTo.Hand()) { OpponentChoosesOne = true },
    ];
}
