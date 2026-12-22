using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefNonlandPermanentsEnteredUnderYourControlCase
    : RecordCase<ConditionDef.NonlandPermanentsEnteredUnderYourControl>
{
    protected override ConditionDef.NonlandPermanentsEnteredUnderYourControl Make() =>
        new ConditionDef.NonlandPermanentsEnteredUnderYourControl(2);
}
