using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefSearchForLandsCase : RecordCase<EffectDef.SearchForLands>
{
    private static ObjectFilter Basic => ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);

    protected override EffectDef.SearchForLands Make() => new(Basic, FoundLandsGo.OntoTheBattlefieldTapped);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Finds = ObjectFilter.Is(CardType.Land) },
        Make() with { To = FoundLandsGo.IntoYourHand },
        Make() with { Count = 2 },
        Make() with { UpTo = true },
        Make() with { ShareALandType = true },
        Make() with { UntapFoundIf = new ConditionDef.YouControlAtLeast(4, ObjectFilter.Is(CardType.Land)) },
        Make() with { SaysCard = true },
    ];
}
