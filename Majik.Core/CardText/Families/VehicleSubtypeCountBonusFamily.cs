using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 109.5, 205.3m, 613.4c. A Vehicle's bonus counts its controller's permanents of a subtype.</summary>
public sealed class VehicleSubtypeCountBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "vehicle-subtype-count-bonus";
    internal const string Project = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349287484";
    private const string Prefix = "This Vehicle gets +1/+1 for each ";
    private const string Suffix = " you control.";

    public VehicleSubtypeCountBonusFamily() : base(FamilyName, "CR 109.5", "CR 205.3m", "CR 301.7a", "CR 613.4c") =>
        Info = Info with { Item = Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Suffix.Length || printed.Face is not null || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || card.Layout is not (null or "normal") || !LineText.IsA(card, "Artifact")
            || !TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Vehicle)) return null;

        var name = text[Prefix.Length..^Suffix.Length];
        return ReadSubtype(name) is not null ? new LineReading(Name, name) : null;
    }

    private static CardSubtype? ReadSubtype(string name) =>
        CreatureTypes.ToSubtype(name) is { } subtype && CreatureTypes.IsCreatureType(subtype) && subtype.ToString() == name
            ? subtype : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && ReadSubtype(reading.Parameters) is { } subtype
            ? $"{Prefix}{subtype}{Suffix}" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && ReadSubtype(reading.Parameters) is { } subtype
            ? Seq.Of<AbilityDef>(Bonus(subtype)) : null;

    private static AbilityDef.Static Bonus(CardSubtype subtype) => new(ContinuousEffectDef.Of(Selector.Source,
        new LayerPart.PtModify(PtFormula.Each(Quantity.Count(Selector.Permanents(ObjectFilter.Is(subtype) & ObjectFilter.YouControl))))));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static
            {
                Effect.Parts: [LayerPart.PtModify
                    {
                        Delta.Power: Quantity.CountOf
                            { Selector: ZoneSelector { Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou) } },
                    }],
            } || !CreatureTypes.IsCreatureType(subtype) || ability != Bonus(subtype)) return null;

        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(ObjectFilter.Is(subtype) & ObjectFilter.YouControl) is not { } filter) return null;
        return AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,\n"
            + $"            new LayerPart.PtModify(PtFormula.Each(Quantity.Count(Selector.Permanents({filter})))))))",
            "Majik.Core.Layers", "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }
}
