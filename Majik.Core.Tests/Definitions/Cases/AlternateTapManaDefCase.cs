using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AlternateTapManaDefCase : RecordCase<AlternateTapManaDef>
{
    private static readonly ObjectFilter Mine = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSubtype.Mine);
    private static readonly ObjectFilter Plant = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSubtype.PowerPlant);

    protected override AlternateTapManaDef Make() => new(new ConditionDef.YouControlBoth(Mine, Plant), "{C}{C}{C}");

    internal override IEnumerable<object> Different() =>
    [
        Make() with { If = new ConditionDef.YouControl(Mine) },
        Make() with { Output = "{C}{C}" },
    ];
}
