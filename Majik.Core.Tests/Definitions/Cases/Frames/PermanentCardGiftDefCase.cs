using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PermanentCardGiftDefCase : FrameCase<PermanentCardGiftDef>
{
    private const string Gift = "Gift a card";
    private static readonly TriggeredAbilityDef Delivery = new(new TriggerDef.EntersSelf(), new EffectDef.GivePromisedCardGift())
    {
        If = new ConditionDef.GiftWasPromised(),
    };

    private static readonly CopyReading GiftMarker = new("its gift keyword",
        (copy, _) => copy.HasEffectiveKeyword(Gift) ? [Gift] : [], eachOnce: true);

    protected override PermanentCardGiftDef Make() => new();

    protected override Shown<BuiltAbility> Built(PermanentCardGiftDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, Gift),
            BuiltAbility.Of<TriggeredAbility>(ability =>
                (ability.KeywordName, (ability.Program as TriggerProgram.FrameProgram)?.Frame), (Gift, Delivery)));

    protected override Shown<CopySighting> OnACopy(PermanentCardGiftDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(GiftMarker, Gift),
            new CopySighting(TriggeredAbilityDefCases.TriggeredAbilityDefCase.OwnTriggeredAbilities, PermanentCardGiftDef.Delivery));
}

internal sealed class GivePromisedCardGiftCase : RecordCase<EffectDef.GivePromisedCardGift>
{
    protected override EffectDef.GivePromisedCardGift Make() => new();
}

internal sealed class GiftWasPromisedCase : RecordCase<ConditionDef.GiftWasPromised>
{
    protected override ConditionDef.GiftWasPromised Make() => new();
}
