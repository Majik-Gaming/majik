using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefEntrantComparedWithSourceCase : RecordCase<ConditionDef.EntrantComparedWithSource>
{
    protected override ConditionDef.EntrantComparedWithSource Make() =>
        new(EntrantMeasure.PowerOrToughness, true, new Affected.ThisObject("this creature"), EntrantComparisonWords.EachCharacteristic);
}
