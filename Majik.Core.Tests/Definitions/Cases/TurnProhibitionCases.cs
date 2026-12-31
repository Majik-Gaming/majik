using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SkipTurnsCase : RecordCase<EffectDef.SkipTurns>
{
    protected override EffectDef.SkipTurns Make() => new(1);

    internal override IEnumerable<object> Different() => [new EffectDef.SkipTurns(2)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EffectDef.SkipTurns(0))];
}

internal sealed class TurnProhibitionCase : RecordCase<EffectDef.TurnProhibition>
{
    protected override EffectDef.TurnProhibition Make() =>
        new(ProhibitedAction.GainLife, ProhibitionScope.Opponents, DurationDef.UntilEndOfTurn);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.TurnProhibition(ProhibitedAction.GainLife, ProhibitionScope.All, DurationDef.UntilEndOfTurn),
        new EffectDef.TurnProhibition(ProhibitedAction.CastNoncreatureSpells, ProhibitionScope.Target, DurationDef.UntilYourNextTurn, 0),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.TurnProhibition(ProhibitedAction.PreventDamage, ProhibitionScope.Opponents, DurationDef.UntilEndOfTurn, null)),
        Refuse(() => new EffectDef.TurnProhibition(ProhibitedAction.GainLife, ProhibitionScope.All, DurationDef.UntilYourNextTurn, null)),
    ];
}

internal sealed class NoManaSpentOnTriggeringSpellCase : RecordCase<ConditionDef.NoManaSpentOnTriggeringSpell>
{
    protected override ConditionDef.NoManaSpentOnTriggeringSpell Make() => new(true);

    internal override IEnumerable<object> Different() => [new ConditionDef.NoManaSpentOnTriggeringSpell(false)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(QuantityDef.Of(1)))
            { If = new ConditionDef.NoManaSpentOnTriggeringSpell(true) }),
    ];
}
