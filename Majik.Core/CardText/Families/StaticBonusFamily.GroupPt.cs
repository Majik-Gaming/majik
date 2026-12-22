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
    public const string GroupPtOther = "group-pt-other";
    public const string GroupPtControlled = "group-pt-controlled";

    private const string Get = " get ";

    private LineReading? ReadGroupPt(string line, CardEntity card)
    {
        var verb = line.IndexOf(Get, StringComparison.Ordinal);
        if (verb < 0 || !line.EndsWith('.') || !line.AsSpan(0, verb).EndsWith(" you control", StringComparison.Ordinal)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || ParseBonus(line.AsSpan(verb + Get.Length, line.Length - verb - Get.Length - 1)) is not { } change
            || AffectedGroupFamily.ReadDeclarationGroup(line[..verb]) is not { } group) return null;

        // Every creature you control, with no subtype (CR 109.5): its citation is the group's words.
        if (group == ControlledGroup)
        {
            var all = new LineReading(Name, Cite(Controlled, change, []));
            return PrintLine(all) == line ? all : null;
        }

        if (SubtypeGroupOf(group) is not { } subject) return null;
        var partition = subject.ExcludesSource ? GroupPtOther : GroupPt;
        var reading = new LineReading(Name, $"{partition} {subject.Subtype} {Signed(change.Power)}/{Signed(change.Toughness)}");
        return PrintLine(reading) == line ? reading : null;
    }

    private static Parts? ParseGroupPt(string parameters)
    {
        var terms = parameters.Split(' ');
        return terms is [var partition, var word, var bonus] && partition is GroupPt or GroupPtOther
            && Enum.TryParse<CardSubtype>(word, out var subtype)
            && subtype.ToString() == word && CreatureTypes.IsCreatureType(subtype)
            && ParseBonus(bonus) is { } change
                ? new Parts(Controlled, change, [], subtype, ExcludesSource: partition == GroupPtOther)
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

    private static string PrintGroupPt(CardSubtype subtype, (int Power, int Toughness) change, bool excludesSource) =>
        $"{SliceInfo.Sentence(AffectedGroupFamily.PrintDeclarationGroup(SubtypeGroup(subtype, excludesSource).Filter)!)}"
        + $"{Get}{Signed(change.Power)}/{Signed(change.Toughness)}.";

    private static ZoneSelector SubtypeGroup(CardSubtype subtype, bool excludesSource) =>
        (ZoneSelector)Selector.Permanents(excludesSource
            ? ObjectFilter.Is(subtype) & ObjectFilter.YouControl & ObjectFilter.Other
            : Creature & ObjectFilter.Is(subtype) & ObjectFilter.YouControl);

    // A bare subtype noun includes Kindred permanents with the subtype (CR 205.3m, 308.2).
    private static (CardSubtype Subtype, bool ExcludesSource)? SubtypeGroupOf(ZoneSelector selector) => selector.Filter switch
    {
        ObjectFilter.And(ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
            ObjectFilter.HasCardSubtype(var subtype)), ObjectFilter.ControlledByYou)
            when CreatureTypes.IsCreatureType(subtype) && selector == SubtypeGroup(subtype, false) => (subtype, false),
        ObjectFilter.And(ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou),
            ObjectFilter.NotTheSource)
            when CreatureTypes.IsCreatureType(subtype) && selector == SubtypeGroup(subtype, true) => (subtype, true),
        _ => null,
    };

    private static string PrintControlledPt((int Power, int Toughness) change) =>
        $"{SliceInfo.Sentence(AffectedGroupFamily.PrintDeclarationGroup(ControlledGroup.Filter)!)}"
        + $"{Get}{Signed(change.Power)}/{Signed(change.Toughness)}.";

    private static ContinuousEffectDef ControlledPtEffect((int Power, int Toughness) change) =>
        ContinuousEffectDef.Of(ControlledGroup, new LayerPart.PtModify(PtFormula.Of(change.Power, change.Toughness)));

    private static ContinuousEffectDef GroupPtEffect(CardSubtype subtype, (int Power, int Toughness) change, bool excludesSource) =>
        ContinuousEffectDef.Of(SubtypeGroup(subtype, excludesSource), new LayerPart.PtModify(PtFormula.Of(change.Power, change.Toughness)));

    private static AbilitySourceCall? WriteGroupPt(ContinuousEffectDef effect)
    {
        if (effect.Affects is not ZoneSelector group || group != ControlledGroup && SubtypeGroupOf(group) is null
            || effect.Duration != DurationDef.WhileAbilityExists
            || effect.Parts is not [LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }]
            || p.Value < 0 || t.Value < 0 || TargetSpecSource.WriteFilter(group.Filter) is not { } filter) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),"
            + $"\n            new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)})))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting");
    }
}
