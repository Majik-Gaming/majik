using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    private const string ProtectionFrom = "protection from ";
    private const string AndFrom = " and from ";

    private LineReading? ReadProtection(string line, string power, string toughness, string keywords)
    {
        var pair = ReadPair(keywords[ProtectionFrom.Length..], AndFrom);
        if (pair.IsDefault) return null;
        var reading = new LineReading(Name, $"{Equipped} {power}/{toughness} {ProtectionFrom}{pair[0].Text}|{pair[1].Text}");
        return PrintLine(reading) == line ? reading : null;
    }

    private static ImmutableArray<ProtectionGrantDef> ReadPair(string text, string separator) =>
        text.Split(separator, StringSplitOptions.None) is [var first, var second]
        && ProtectionGrantDef.Read(first) is { } a && ProtectionGrantDef.Read(second) is { } b && a.Quality != b.Quality
            ? [a, b] : default;

    // CR 613.1f, 613.4c, 613.6. One effect changes P/T and gives two independent abilities.
    private static ContinuousEffectDef ProtectionEffect((int Power, int Toughness) change,
        ImmutableArray<ProtectionGrantDef> protections) =>
        ContinuousEffectDef.Of(Selector.AttachedTo,
            new LayerPart.PtModify(PtFormula.Of(change.Power, change.Toughness)),
            new LayerPart.Abilities(AbilityChange.Add(protections[0], protections[1])));

    private static AbilitySourceCall? WritePairedProtection(ContinuousEffectDef effect)
    {
        if (effect.Parts is not [LayerPart.PtModify { Delta: { Power: Quantity.Constant power, Toughness: Quantity.Constant toughness } },
            LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: [ProtectionGrantDef first, ProtectionGrantDef second] } }]
            || first.Quality == second.Quality || !effect.Equals(ProtectionEffect((power.Value, toughness.Value), [first, second])))
            return null;
        return AbilitySourceCall.Needing(
            "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,"
            + $"\n            new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(power.Value)}, {DefinitionLiterals.Number(toughness.Value)})),"
            + $"\n            new LayerPart.Abilities(AbilityChange.Add(new ProtectionGrantDef({DefinitionLiterals.Literal(first.Text)}), "
            + $"new ProtectionGrantDef({DefinitionLiterals.Literal(second.Text)}))))))",
            "Majik.Core.Definitions", "Majik.Core.Layers", "Majik.Core.Targeting");
    }
}
