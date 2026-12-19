using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="ConditionDef.ALibraryHasAtMost"/> (#5662).</summary>
internal sealed class ConditionDefALibraryHasAtMostCase : RecordCase<ConditionDef.ALibraryHasAtMost>
{
    protected override ConditionDef.ALibraryHasAtMost Make() => new ConditionDef.ALibraryHasAtMost(20);

    internal override IEnumerable<object> Different() => [new ConditionDef.ALibraryHasAtMost(10)];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new ConditionDef.ALibraryHasAtMost(0),
        () => _ = new ConditionDef.ALibraryHasAtMost(-1),
    ];
}
