using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A standalone living weapon ability on an Equipment (CR 702.92a, 207.2).</summary>
public sealed class LivingWeaponFamily() : WholeLineFamily("living-weapon", "CR 702.92a", "CR 701.3", "CR 207.2")
{
    private const string Parameters = "germ";

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.Bare(text) == EquipmentEntry.LivingWeapon
            && TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Equipment)
                ? new LineReading(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } ? EquipmentEntry.LivingWeapon : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(EquipmentEntry.LivingWeapon)) : null;
}
