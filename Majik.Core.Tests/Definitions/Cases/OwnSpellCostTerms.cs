using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefPartySizeCase : RecordCase<QuantityDef.PartySize>
{
    protected override QuantityDef.PartySize Make() => new();
}

internal sealed class QuantityDefDevotionCountCase : RecordCase<QuantityDef.DevotionCount>
{
    protected override QuantityDef.DevotionCount Make() => new(ManaColor.Black);
}

internal sealed class ConditionDefYourTurnCase : RecordCase<ConditionDef.YourTurn>
{
    protected override ConditionDef.YourTurn Make() => new();
}

internal sealed class ConditionDefYouControlBothCase : RecordCase<ConditionDef.YouControlBoth>
{
    protected override ConditionDef.YouControlBoth Make() =>
        new(ObjectFilter.Is(CardType.Artifact), ObjectFilter.Is(CardType.Enchantment));
}

internal sealed class ConditionDefOpponentControlsCase : RecordCase<ConditionDef.OpponentControls>
{
    protected override ConditionDef.OpponentControls Make() =>
        new(new ConditionDef.YouControlAtLeast(7, ObjectFilter.Is(CardType.Land)));
}
