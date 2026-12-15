using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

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

        protected override Shown<BuiltAbility> Built(CostModifierDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<CostModifierAbility>(ability => ability.Definition, frame));

        protected override Shown<CopySighting> OnACopy(CostModifierDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(OwnCostModifiers, frame));
    }
}
