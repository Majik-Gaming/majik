using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="ConditionDef.TargetIs"/>.</summary>
internal sealed class ConditionDefTargetIsCase : RecordCase<ConditionDef.TargetIs>
{
    protected override ConditionDef.TargetIs Make() => new(0, ObjectFilter.Is(CardType.Creature));

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.TargetIs(1, ObjectFilter.Is(CardType.Creature)), new ConditionDef.TargetIs(0, ObjectFilter.Is(CardType.Land))];
}
