using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class KickedEntryCountersDefCase : FrameCase<KickedEntryCountersDef>
{
    protected override KickedEntryCountersDef Make() => new(2, "Trample", "Cast Fixture");

    protected override Shown<BuiltAbility> Built(KickedEntryCountersDef frame) =>
        Shown<BuiltAbility>.Nothing("the entry effect is a replacement");

    protected override Shown<CopySighting> OnACopy(KickedEntryCountersDef frame) =>
        Shown<CopySighting>.Nothing("a copy was not kicked, so it shows no counters and no keyword (CR 707.2)");

    protected override int Replacements(KickedEntryCountersDef frame) => 1;

    internal override IEnumerable<object> Different() =>
        [new KickedEntryCountersDef(3, "Trample", "Cast Fixture"), new KickedEntryCountersDef(2, null, "Cast Fixture"),
            new KickedEntryCountersDef(2, "Trample", "Another Fixture")];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new KickedEntryCountersDef(0, null, "Cast Fixture"))];
}
