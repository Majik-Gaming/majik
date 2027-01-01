using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefBecomesTappedCase : RecordCase<TriggerDef.BecomesTapped>
{
    protected override TriggerDef.BecomesTapped Make() => new("this creature");

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.BecomesTapped("this artifact"),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Is(CardType.Creature), Whose: TriggerPlayer.You),
        new TriggerDef.BecomesTapped(What: ObjectFilter.Is(CardType.Land), Attached: "enchanted land", SaysWhen: true),
        new TriggerDef.BecomesTapped("this creature", Untapped: true),
    ];
}
