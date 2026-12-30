using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefPlayerCyclesCase : RecordCase<TriggerDef.PlayerCycles>
{
    protected override TriggerDef.PlayerCycles Make() => new(TriggerPlayer.APlayer);

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.PlayerCycles(TriggerPlayer.You),
        new TriggerDef.PlayerCycles(TriggerPlayer.APlayer, another: true),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new TriggerDef.PlayerCycles((TriggerPlayer)99))];
}

internal sealed class TriggerDefEntersOrWatchedCase : RecordCase<TriggerDef.EntersOrWatched>
{
    protected override TriggerDef.EntersOrWatched Make() =>
        new(new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent, exceptFirstInDrawStep: true));

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.EntersOrWatched(new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent, 2)),
        new TriggerDef.EntersOrWatched(
            new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent, exceptFirstInDrawStep: true), "this creature"),
        new TriggerDef.EntersOrWatched(Cast(5), "this creature"),
        new TriggerDef.EntersOrWatched(Cast(6), "this creature"),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new TriggerDef.EntersOrWatched(new TriggerDef.AttacksSelf())),
        // A joined cast is a cast of yours.
        Refuse(() => new TriggerDef.EntersOrWatched(new TriggerDef.SpellCast(TriggerPlayer.APlayer, null))),
    ];

    private static TriggerDef.SpellCast Cast(int manaValue) =>
        new(TriggerPlayer.You, null) { ManaValue = new TriggerDef.SpellCast.ManaValueTest.AtLeast(manaValue) };
}

internal sealed class EffectDefDrawIfYouDoDiscardCase : RecordCase<EffectDef.DrawIfYouDoDiscard>
{
    protected override EffectDef.DrawIfYouDoDiscard Make() =>
        new(new EffectDef.Draw(QuantityDef.Of(1)), new EffectDef.Discard(1));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DrawIfYouDoDiscard(new EffectDef.Draw(QuantityDef.Of(2)), new EffectDef.Discard(1)),
    ];
}

internal sealed class ExertAsItAttacksDefCase : FrameCase<ExertAsItAttacksDef>
{
    private static readonly CopyReading Costs = new("its optional attack costs", (copy, _) =>
        copy.EffectiveAbilities.OfType<ExertAsItAttacksAbility>()
            .Select(cost => (object?)(cost.OnlyIfNotExertedThisTurn, ReferenceEquals(cost.Permanent, copy))));

    protected override ExertAsItAttacksDef Make() => new(Linked("draw a card", 1));

    internal override IEnumerable<object> Different() =>
    [
        new ExertAsItAttacksDef(Linked("draw two cards", 2)),
        new ExertAsItAttacksDef(Linked("draw a card", 1), onlyIfNotExerted: true),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new ExertAsItAttacksDef(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(QuantityDef.Of(1))))),
        Refuse(() => new ExertAsItAttacksDef(
            new TriggeredAbilityDef(new TriggerDef.Reflexive(), new EffectDef.Draw(QuantityDef.Of(1))))),
    ];

    protected override Shown<BuiltAbility> Built(ExertAsItAttacksDef frame) => Shown<BuiltAbility>.Of(
        BuiltAbility.Of<ExertAsItAttacksAbility>(cost => cost.OnlyIfNotExertedThisTurn, frame.OnlyIfNotExerted));

    protected override Shown<CopySighting> OnACopy(ExertAsItAttacksDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Costs, (frame.OnlyIfNotExerted, true)));

    private static TriggeredAbilityDef Linked(string words, int cards) =>
        new(new TriggerDef.Reflexive(words), new EffectDef.Draw(QuantityDef.Of(cards)));
}
