using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefAttacksAloneCase : RecordCase<TriggerDef.AttacksAlone>
{
    protected override TriggerDef.AttacksAlone Make() =>
        new(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature)));

    protected override IEnumerable<TriggerDef.AttacksAlone> Different() => [Make() with { DirectPlayer = true }];
}
