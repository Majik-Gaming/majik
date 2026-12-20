using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    public const string GroupKeywords = "group-keywords";

    private const string Controlled = "creatures-you-control";
    private const string OtherControlled = "other-creatures-you-control";
    private const string Attacking = "attacking-creatures-you-control";
    private const string Have = " have ";

    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);
    private static readonly ZoneSelector ControlledGroup = (ZoneSelector)Selector.Permanents(Creature & ObjectFilter.YouControl);
    private static readonly ZoneSelector OtherControlledGroup = (ZoneSelector)Selector.Permanents(ControlledGroup.Filter & ObjectFilter.Other);
    private static readonly ZoneSelector AttackingGroup =
        (ZoneSelector)Selector.Permanents(Creature & ObjectFilter.Attacking & ObjectFilter.YouControl);

    private LineReading? ReadGroup(string line, CardEntity card)
    {
        var verb = line.IndexOf(Have, StringComparison.Ordinal);
        if (verb <= 0 || !line.EndsWith('.') || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var subject = line[..verb];
        var group = subject switch
        {
            "Creatures you control" => Controlled,
            "Other creatures you control" => OtherControlled,
            "Attacking creatures you control" => Attacking,
            _ => null,
        };
        if (group is null) return null;
        var keyword = line[(verb + Have.Length)..^1];
        if (!IsReadKeyword(keyword) || AffectedGroupFamily.ReadDeclarationGroup(subject) != Group(group))
            return null;
        var reading = new LineReading(Name, Cite(group, null, [keyword]));
        return PrintLine(reading) == line ? reading : null;
    }

    private static string PrintGroup(Parts parts) =>
        $"{SliceInfo.Sentence(AffectedGroupFamily.PrintDeclarationGroup(Group(parts.Subject).Filter)!)}{Have}{parts.Keywords[0]}.";

    private static ZoneSelector Group(string subject) => subject switch
    {
        Attacking => AttackingGroup,
        OtherControlled => OtherControlledGroup,
        _ => ControlledGroup,
    };

    // CR 611.3a, 613.1f. The grant follows the source's controller and current combat membership.
    internal static AbilityDef.Static GroupKeyword(string keyword, bool attacking = false) =>
        GroupKeyword(keyword, attacking ? Attacking : Controlled);

    private static AbilityDef.Static GroupKeyword(string keyword, string subject) =>
        new(ContinuousEffectDef.Of(Group(subject), new LayerPart.Abilities(AbilityChange.AddKeywords(keyword))));

    private static AbilitySourceCall? WriteGroup(ContinuousEffectDef effect)
    {
        if (effect.Affects is not ZoneSelector group || group != ControlledGroup && group != AttackingGroup && group != OtherControlledGroup
            || effect.Duration != DurationDef.WhileAbilityExists
            || effect.Parts is not [LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: [AbilityDef.Keyword keyword] } }]
            || !IsReadKeyword(SliceInfo.Lower(keyword.Name)) || keyword != new AbilityDef.Keyword(keyword.Name)
            || TargetSpecSource.WriteFilter(group.Filter) is not { } filter) return null;

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),"
            + $"\n            new LayerPart.Abilities(AbilityChange.AddKeywords({DefinitionLiterals.Literal(keyword.Name)})))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting");
    }
}
