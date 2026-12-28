using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="CostDef.TapPermanents"/> (#6325).</summary>
internal sealed class CostDefTapPermanentsCase : RecordCase<CostDef.TapPermanents>
{
    protected override CostDef.TapPermanents Make() => new(2, "artifacts and/or creatures");

    internal override IEnumerable<object> Different() =>
    [
        CostDef.TapPermanents.ChosenX("artifacts and/or creatures"),
        new CostDef.TapPermanents(3, "artifacts and/or creatures"),
        new CostDef.TapPermanents(2, "creatures"),
        new CostDef.TapPermanents(2, "artifacts and/or creatures", excludeSource: true),
    ];

    // A count the card cannot print in words, a number the noun does not agree with, and a word that names nothing.
    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new CostDef.TapPermanents(0, "creatures")),
        Refuse(() => new CostDef.TapPermanents(11, "creatures")),
        Refuse(() => new CostDef.TapPermanents(1, "creatures")),
        Refuse(() => new CostDef.TapPermanents(2, "creature")),
        Refuse(() => new CostDef.TapPermanents(1, "thing")),
        Refuse(() => new CostDef.TapPermanents(1, " ")),
    ];
}
