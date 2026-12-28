using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefWhenYouDoCase : RecordCase<EffectDef.WhenYouDo>
{
    protected override EffectDef.WhenYouDo Make() => new(new EffectDef.Discard(1), new ActionResultCondition(),
        new TriggeredAbilityDef(new TriggerDef.Reflexive(), new EffectDef.Draw(QuantityDef.Of(1))));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.WhenYouDo(new EffectDef.Discard(2) { UpTo = true },
            new ActionResultCondition(!ObjectFilter.Is(CardType.Land)),
            new TriggeredAbilityDef(new TriggerDef.Reflexive("draw a card"), new EffectDef.Draw(QuantityDef.Of(1))),
            new EffectDef.Draw(QuantityDef.Of(2))),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.WhenYouDo(new EffectDef.Discard(1), new ActionResultCondition(),
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(QuantityDef.Of(1))))),
    ];
}

internal sealed class ActionResultConditionCase : RecordCase<ActionResultCondition>
{
    protected override ActionResultCondition Make() => new();

    internal override IEnumerable<object> Different() => [new ActionResultCondition(ObjectFilter.Is(CardType.Creature))];
}
