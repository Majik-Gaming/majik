using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GroupBonusWithConditionalKeywordsDefCase : FrameCase<GroupBonusWithConditionalKeywordsDef>
{
    protected override GroupBonusWithConditionalKeywordsDef Make() =>
        new(ObjectFilter.Is(CardType.Creature), 1, 1, ObjectFilter.Any, Seq.Of(new AbilityDef.Keyword("Vigilance")));

    protected override Shown<BuiltAbility> Built(GroupBonusWithConditionalKeywordsDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(GroupBonusWithConditionalKeywordsDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(new CopyReading("its live conditional keyword grant",
            (copy, _) => copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
                .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.IsLive())
                .SelectMany(effect => effect.Def.Parts.OfType<LayerPart.Abilities>())
                .SelectMany(part => ((AbilityChange.AddAbilities)part.Change).Added)), new AbilityDef.Keyword("Vigilance")));
}
