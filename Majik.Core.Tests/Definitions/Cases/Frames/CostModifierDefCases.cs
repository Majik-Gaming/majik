using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in CostModifierDef (#6085, PR B).</summary>
internal static class CostModifierDefCases
{
    internal sealed class CostModifierDefCase : FrameCase<CostModifierDef>
    {
        protected override CostModifierDef Make() => new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Any,
            CostCondition.OutsideCastersTurn, CostOperation.Increase, Generic: 3);

        // CR 601.2f: each printed cost modifier is one ability carrying its own definition.
        private static readonly CopyReading OwnCostModifiers = new("its own cost modifiers",
            (copy, _) => copy.Abilities.OfType<CostModifierAbility>().Select(ability => (object?)ability.Definition));

        // CR 702.41a, 702.125a: a cost line printed as a keyword has that keyword beside it.
        protected override Shown<BuiltAbility> Built(CostModifierDef frame)
        {
            var modifier = BuiltAbility.Of<CostModifierAbility>(ability => ability.Definition, frame);
            return frame.PrintedKeyword == CostKeyword.None
                ? Shown<BuiltAbility>.Of(modifier)
                : Shown<BuiltAbility>.Of(
                    BuiltAbility.Of<KeywordAbility>(keyword => keyword.Keyword, frame.PrintedKeyword.ToString()), modifier);
        }

        protected override Shown<CopySighting> OnACopy(CostModifierDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(OwnCostModifiers, frame));
    }
}
