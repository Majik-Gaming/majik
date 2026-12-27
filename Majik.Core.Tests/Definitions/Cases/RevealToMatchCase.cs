using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RevealToMatchCase : RecordCase<EffectDef.RevealToMatch>
{
    protected override EffectDef.RevealToMatch Make() =>
        new(RevealMatch.ChosenKind, RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Match = RevealMatch.Nonland },
        Make() with { Hit = RevealHitDestination.Keep },
        Make() with { Remainder = RevealRemainderDestination.ChosenBottom },
    ];
}
