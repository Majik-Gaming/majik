using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAndDistributeCase : RecordCase<EffectDef.LookAndDistribute>
{
    protected override EffectDef.LookAndDistribute Make() => new(3, Seq.Of(
        EffectDef.LookDestination.Hand, EffectDef.LookDestination.Graveyard, EffectDef.LookDestination.Bottom));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Count = 4 },
        Make() with { Remainder = EffectDef.LookRemainder.ChosenBottom },
        Make() with { Remainder = EffectDef.LookRemainder.Exile },
        Make() with { MayDecline = true },
        Make() with { Destinations = Seq.Of(EffectDef.LookDestination.Hand, EffectDef.LookDestination.Top,
            EffectDef.LookDestination.Bottom) },
    ];
}
