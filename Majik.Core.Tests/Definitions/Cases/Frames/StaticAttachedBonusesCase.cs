using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticAttachedBonusesCase : FrameCase<StaticAttachedBonuses>
{
    private static readonly CopyReading Arms = new("its attached arms",
        (copy, face) => copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.RequiredAbility is not null
                && effect.Def.Affects is AttachedToSelector
                && !face.Abilities.OfType<AbilityDef.Static>().Any(separate => effect.Def.Equals(separate.Effect)))
            .Select(effect => (object?)effect.Def));

    protected override StaticAttachedBonuses Make() => new(Seq.Of(
        Bonus(ObjectFilter.Attacking, 1, 1),
        Bonus(!ObjectFilter.Attacking, -1, -1)));

    private static AbilityDef.Static Bonus(ObjectFilter guard, int power, int toughness) =>
        new(ContinuousEffectDef.Of(Selector.AttachedToMatching(guard), new LayerPart.PtModify(PtFormula.Of(power, toughness))));

    protected override Shown<BuiltAbility> Built(StaticAttachedBonuses frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticAttachedBonuses frame) =>
        Shown<CopySighting>.Of(new CopySighting(Arms, [.. frame.Bonuses.Select(bonus => (object?)bonus.Effect)]));
}
