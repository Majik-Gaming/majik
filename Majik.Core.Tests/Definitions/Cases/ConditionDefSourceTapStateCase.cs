using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSourceTapStateCase : RecordCase<ConditionDef.SourceTapState>
{
    protected override ConditionDef.SourceTapState Make() => new(new Affected.ThisObject("this artifact"), false);
    internal override IEnumerable<object> Different() =>
        [new ConditionDef.SourceTapState(new Affected.ThisObject("this creature"), false),
         new ConditionDef.SourceTapState(new Affected.ThisObject("this artifact"), true),
         Make() with { ChecksEnchantedCreature = true }];
}
