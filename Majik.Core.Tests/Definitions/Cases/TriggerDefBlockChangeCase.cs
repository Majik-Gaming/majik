using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefBlockChangeCase : RecordCase<TriggerDef.BlockChange>
{
    protected override TriggerDef.BlockChange Make() => new(TriggerDef.BlockEventKind.Either,
        ObjectFilter.Is(CardType.Creature), TriggerPlayer.You)
    {
        Another = true, Opposite = ObjectFilter.HasKeyword("Flying") & ObjectFilter.Is(CardType.Creature), PerPair = true,
    };
}
