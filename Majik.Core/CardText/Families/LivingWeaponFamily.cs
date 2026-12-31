using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Standalone Equipment keywords that create their own bearer (CR 702.92a, 702.163a, 702.182a).</summary>
public sealed class LivingWeaponFamily() : WholeLineFamily("living-weapon", "CR 702.92a", "CR 702.163a", "CR 702.182a", "CR 701.3", "CR 207.2")
{
    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.Bare(text) is var keyword
            && EquipmentEntry.PrintedToken(keyword) is not null
            && TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Equipment)
                ? new LineReading(Name, keyword == EquipmentEntry.LivingWeapon ? "germ" : keyword) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is not { Self: null, Rest: null } ? null
            : reading.Parameters == "germ" ? EquipmentEntry.LivingWeapon
            : reading.Parameters != EquipmentEntry.LivingWeapon && EquipmentEntry.PrintedToken(reading.Parameters) is not null
                ? reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } keyword ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(keyword)) : null;
}
