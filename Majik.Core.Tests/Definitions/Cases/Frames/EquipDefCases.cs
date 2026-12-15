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

/// <summary>The frame cases of the records declared in EquipDef (#6085, PR B).</summary>
internal static class EquipDefCases
{
    internal sealed class EquipDefCase : FrameCase<EquipDef>
    {
        protected override EquipDef Make() => new EquipDef("{2}");

        // CR 702.6a: an equip line is its own ability type, which carries no definition, and the keyword beside it (CR 707.2: copiable).
        private static readonly CopyReading OwnEquipAbilities = new("its own equip abilities",
            (copy, _) => copy.Abilities.OfType<EquipActivatedAbility>().Where(ability => ReferenceEquals(ability.Source, copy))
                .Select(ability => (object?)ability.EquipCost));

        private static readonly CopyReading EquipKeyword = new("the Equip keyword",
            (copy, _) => copy.HasEffectiveKeyword("Equip") ? ["Equip"] : [], eachOnce: true);

        protected override Shown<BuiltAbility> Built(EquipDef frame) =>
            Shown<BuiltAbility>.Of(
                BuiltAbility.Of<KeywordAbility>(keyword => keyword.Keyword, "Equip"),
                BuiltAbility.Of<EquipActivatedAbility>(ability => ability.EquipCost, ManaCost.Parse(frame.Cost)));

        protected override Shown<CopySighting> OnACopy(EquipDef frame) =>
            Shown<CopySighting>.Of(
                new CopySighting(OwnEquipAbilities, ManaCost.Parse(frame.Cost)),
                new CopySighting(EquipKeyword, "Equip"));
    }
}
