using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticBonusPairCase : FrameCase<StaticBonusPair>
{
    private static readonly CopyReading PairEffects = new("its two continuous effects",
        (copy, _) => copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.RequiredAbility is not null)
            .Select(effect => (object?)effect.Def));

    protected override StaticBonusPair Make()
    {
        var guard = ObjectFilter.YouControlYourCommander;
        return new(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.SourceMatching(guard),
                new LayerPart.PtModify(PtFormula.Of(2, 2)))),
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(new ObjectFilter.SourceMatches(guard)
                & (ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
                new LayerPart.Abilities(AbilityChange.AddKeywords("Vigilance")))));
    }

    protected override Shown<BuiltAbility> Built(StaticBonusPair frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticBonusPair frame) =>
        Shown<CopySighting>.Of(new CopySighting(PairEffects, frame.SourceBonus.Effect),
            new CopySighting(PairEffects, frame.GroupBonus.Effect));
}
