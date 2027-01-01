using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSourceCardTypeCase : RecordCase<ConditionDef.SourceCardType>
{
    protected override ConditionDef.SourceCardType Make() =>
        new(new Affected.ThisObject("this permanent"), CardType.Enchantment);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Source = new Affected.ThisObject("this enchantment") },
        Make() with { Type = CardType.Creature },
    ];
}
