using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EscapeDefCase : FrameCase<EscapeDef>
{
    protected override EscapeDef Make() => new("{3}{B}", 5);

    internal override IEnumerable<object> Different() => [new EscapeDef("{B}", 5), new EscapeDef("{3}{B}", 4)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EscapeDef("{3}{B}", 1))];

    protected override Shown<BuiltAbility> Built(EscapeDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
            (EscapeDef.KeywordName, frame.Cost)));

    protected override Shown<CopySighting> OnACopy(EscapeDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("only an instant has an escape definition, and no card of it is copied as an object");
}
