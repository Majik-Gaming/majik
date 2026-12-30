using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ChooseFromRevealedHandCase : RecordCase<EffectDef.ChooseFromRevealedHand>
{
    protected override EffectDef.ChooseFromRevealedHand Make() => new(0, ObjectFilter.Is(CardType.Creature), HandCardGoes.Discard);
    internal override IEnumerable<object> Different() =>
        [Make() with { Slot = 1 }, Make() with { Quality = ObjectFilter.Any }, Make() with { To = HandCardGoes.Exile }];
}

internal sealed class PermitPlayCase : RecordCase<EffectDef.PermitPlay>
{
    protected override EffectDef.PermitPlay Make() => new(Referent.DiscardedCard, ExilePlayExpiry.EndOfTurn);
    internal override IEnumerable<object> Different() => [Make() with { Until = ExilePlayExpiry.EndOfYourNextTurn }];
}

internal sealed class ChooseNameThenExileCase : RecordCase<EffectDef.ChooseNameThenExile>
{
    protected override EffectDef.ChooseNameThenExile Make() =>
        new(0, 4, new EffectDef.PlayersDraw(new Drawers.Target(0), new QuantityDef.ExiledFromHandThisWay()));
    internal override IEnumerable<object> Different() =>
        [Make() with { Slot = 1 }, Make() with { AtMost = null }, Make() with { Then = null }];
}

internal sealed class ExiledFromHandThisWayCase : RecordCase<QuantityDef.ExiledFromHandThisWay>
{
    protected override QuantityDef.ExiledFromHandThisWay Make() => new();
}

internal sealed class YouDiscardCardCase : RecordCase<TriggerDef.YouDiscardCard>
{
    protected override TriggerDef.YouDiscardCard Make() => new();
}

internal sealed class YourSecondMainPhaseCase : RecordCase<TriggerDef.YourSecondMainPhase>
{
    protected override TriggerDef.YourSecondMainPhase Make() => new();
}
