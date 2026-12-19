using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    public const string GroupPt = "group-pt";

    private const string Get = " get ";

    private LineReading? ReadGroupPt(string line, CardEntity card)
    {
        var verb = line.IndexOf(Get, StringComparison.Ordinal);
        if (verb < 0 || !line.EndsWith('.') || !line.AsSpan(0, verb).EndsWith(" creatures you control", StringComparison.Ordinal)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || ParseBonus(line.AsSpan(verb + Get.Length, line.Length - verb - Get.Length - 1)) is not { } change
            || AffectedGroupFamily.ReadDeclarationGroup(line[..verb]) is not { } group
            || SubtypeOf(group) is not { } subtype) return null;

        var reading = new LineReading(Name, $"{GroupPt} {subtype} {Signed(change.Power)}/{Signed(change.Toughness)}");
        return PrintLine(reading) == line && LineText.UnconditionalParagraph(card, line) is { Face: null }
            && !InQuotation(card.OracleText, line) ? reading : null;
    }

    private static Parts? ParseGroupPt(string parameters)
    {
        var terms = parameters.Split(' ');
        return terms is [GroupPt, var word, var bonus] && Enum.TryParse<CardSubtype>(word, out var subtype)
            && subtype.ToString() == word && CreatureTypes.IsCreatureType(subtype)
            && ParseBonus(bonus) is { } change
                ? new Parts(Controlled, change, [], subtype)
                : null;
    }

    private static (int Power, int Toughness)? ParseBonus(ReadOnlySpan<char> bonus)
    {
        var slash = bonus.IndexOf('/');
        if (slash < 2 || slash + 2 >= bonus.Length || bonus[0] != '+' || bonus[slash + 1] != '+') return null;
        var power = bonus[1..slash];
        var toughness = bonus[(slash + 2)..];
        if (power.Length > 1 && power[0] == '0' || toughness.Length > 1 && toughness[0] == '0') return null;
        return int.TryParse(power, NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            && int.TryParse(toughness, NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? (p, t) : null;
    }

    private static string PrintGroupPt(CardSubtype subtype, (int Power, int Toughness) change) =>
        $"{AffectedGroupFamily.PrintDeclarationGroup(SubtypeGroup(subtype).Filter)}{Get}{Signed(change.Power)}/{Signed(change.Toughness)}.";

    private static ZoneSelector SubtypeGroup(CardSubtype subtype) =>
        (ZoneSelector)Selector.Permanents(Creature & ObjectFilter.Is(subtype) & ObjectFilter.YouControl);

    private static CardSubtype? SubtypeOf(ZoneSelector selector) =>
        selector.Filter is ObjectFilter.And(ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.HasCardSubtype(var subtype)), ObjectFilter.ControlledByYou)
            && CreatureTypes.IsCreatureType(subtype) && selector == SubtypeGroup(subtype) ? subtype : null;

    private static ContinuousEffectDef GroupPtEffect(CardSubtype subtype, (int Power, int Toughness) change) =>
        ContinuousEffectDef.Of(SubtypeGroup(subtype), new LayerPart.PtModify(PtFormula.Of(change.Power, change.Toughness)));

    private static AbilitySourceCall? WriteGroupPt(ContinuousEffectDef effect)
    {
        if (effect.Affects is not ZoneSelector group || SubtypeOf(group) is null
            || effect.Duration != DurationDef.WhileAbilityExists
            || effect.Parts is not [LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }]
            || p.Value < 0 || t.Value < 0 || TargetSpecSource.WriteFilter(group.Filter) is not { } filter) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),"
            + $"\n            new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)})))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting");
    }

    // The lookup also considers quotations that span paragraphs. A continuation can contain the complete wording.
    private static bool InQuotation(string? oracle, string line)
    {
        if (oracle is null || oracle.AsSpan().IndexOfAny('"', '“') < 0) return false;
        var straight = false;
        var curly = 0;
        foreach (var paragraph in LineSplitter.Paragraphs(oracle))
        {
            if ((straight || curly > 0) && paragraph.StartsWith(line, StringComparison.Ordinal))
            {
                var suffix = paragraph.AsSpan(line.Length).TrimStart();
                if (suffix.IsEmpty || (straight && suffix[0] == '"') || (curly > 0 && suffix[0] == '”')) return true;
            }
            foreach (var character in paragraph)
            {
                if (character == '"') straight = !straight;
                else if (character == '“') curly++;
                else if (character == '”' && curly > 0) curly--;
            }
        }
        return false;
    }
}
