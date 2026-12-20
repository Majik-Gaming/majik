using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QualifiedCreatureEntryCopyDefCase : FrameCase<QualifiedCreatureEntryCopyDef>
{
    protected override QualifiedCreatureEntryCopyDef Make() =>
        new("Fixture Dragon", 4, CardSubtype.Dragon, new AbilityDef.Keyword("Flying"));

    internal override IEnumerable<object> Different()
    {
        var copy = Make();
        return
        [
            copy with { Origin = "Another Dragon" },
            copy with { MinimumPower = 5 },
            copy with { AddedSubtype = CardSubtype.Bear },
            copy with { AddedKeyword = new AbilityDef.Keyword("Reach") },
        ];
    }

    protected override Shown<BuiltAbility> Built(QualifiedCreatureEntryCopyDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 614.12: the entry choice is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(QualifiedCreatureEntryCopyDef frame) =>
        Shown<CopySighting>.Nothing("CR 707.2: the copied entry choice registers its own replacement, counted by Replacements");

    protected override int Replacements(QualifiedCreatureEntryCopyDef frame) => 1;
}
