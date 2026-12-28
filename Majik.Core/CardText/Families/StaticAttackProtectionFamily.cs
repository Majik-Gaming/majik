using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 303.4, 508.1c, 611.3a, 613.11. One static ability restricts a live group or current host.</summary>
public sealed class StaticAttackProtectionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-attack-protection";
    private const string Monarch = "As long as you're the monarch, ";
    private const string Gets = " gets ";
    private const string Has = ", has ";
    private const string JoinedBan = ", and" + ForbidAttackEffectFamily.Ban;

    protected override IReadOnlyList<string> RequiredWords { get; } = [ForbidAttackEffectFamily.Ban];

    public StaticAttackProtectionFamily() : base(FamilyName, "CR 303.4", "CR 508.1c", "CR 611.3a", "CR 613.11") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349015682" };

    protected override LineReading? ReadPrintedLine(PrintedLine paragraph, CardEntity card, string text)
    {
        if (paragraph is not { Face: null, IsModal: false, Section.Kind: SectionKind.None }
            || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = LineText.Bare(text);
        if (!line.EndsWith('.')) return null;
        var frame = Parse(line[..^1], out var subject);
        return frame is not null && (StaticRuleSubject.Host(subject) is null || StaticRuleSubject.HasAttachmentType(card, subject))
            ? new(Name, line[..^1]) : null;
    }

    protected override string? PrintLine(LineReading reading) => Parse(reading.Parameters, out _) is not null
        ? reading.Parameters + "." : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading.Parameters, out _) is { } frame
        ? Seq.Of<AbilityDef>(frame) : null;

    private static FrameDef? Parse(string text, out string subject)
    {
        subject = "";
        var monarch = text.StartsWith(Monarch, StringComparison.Ordinal);
        var words = monarch ? SliceInfo.Sentence(text[Monarch.Length..]) : text;
        var joined = words.IndexOf(JoinedBan, StringComparison.Ordinal);
        var at = joined < 0 ? words.IndexOf(ForbidAttackEffectFamily.Ban, StringComparison.Ordinal) : joined;
        if (at <= 0) return null;
        var defended = words[(at + (joined < 0 ? ForbidAttackEffectFamily.Ban.Length : JoinedBan.Length))..];
        var kinds = ForbidAttackEffectFamily.Kinds(defended);
        if (kinds == 0) return null;
        subject = words[..at];
        (int Power, int Toughness)? bonus = null;
        AbilityDef.Keyword? keyword = null;
        if (joined >= 0)
        {
            var gets = subject.IndexOf(Gets, StringComparison.Ordinal);
            var has = subject.IndexOf(Has, StringComparison.Ordinal);
            if (gets <= 0 || has <= gets + Gets.Length
                || StaticBonusFamily.ParseBonus(subject.AsSpan(gets + Gets.Length, has - gets - Gets.Length)) is not { } pt
                || subject.AsSpan(gets + Gets.Length, has - gets - Gets.Length).ToString()
                    != $"{StaticBonusFamily.Signed(pt.Power)}/{StaticBonusFamily.Signed(pt.Toughness)}") return null;
            var printed = subject[(has + Has.Length)..];
            if (!StaticBonusFamily.IsReadKeyword(printed)) return null;
            (subject, bonus, keyword) = (subject[..gets], pt, new AbilityDef.Keyword(SliceInfo.Sentence(printed)));
        }

        var selector = StaticRuleSubject.Host(subject);
        if (selector is null && joined < 0)
            selector = AffectedGroupFamily.ReadDeclarationGroup(subject, modifiers: true);
        if (selector is null || WriteSelector(selector, new DefinitionSourceWriter("")) is null) return null;
        var condition = monarch ? ObjectFilter.YouAreTheMonarch : ObjectFilter.Any;
        return RuleEffects.StaticForbidsAttack(selector, kinds, condition, AttackProtection.You, bonus, keyword);
    }

    private static string? WriteSelector(Selector selector, DefinitionSourceWriter writer) => selector switch
    {
        AttachedToSelector { Filter: var filter } when writer.Filter(filter) is { } host => $"Selector.AttachedToMatching({host})",
        ZoneSelector { Filter: var filter } zone when zone == Selector.Permanents(filter) && writer.Filter(filter) is { } group
            => $"Selector.Permanents({group})",
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        var writer = new DefinitionSourceWriter(cardName);
        if (ability is not RuleEffects.StaticAttackRule { Definition.Parts:
                [LayerPart.Rule { Change: RuleChange.ForbidsAttack { Protects: AttackProtection.You } rule }] } attack
            || WriteSelector(attack.Definition.Affects, writer) is not { } selector) return null;
        var condition = rule.When == ObjectFilter.Any ? "ObjectFilter.Any" : ConditionalCombatRestrictionFamily.WriteFilter(rule.When);
        if (condition is null) return null;
        var kwargs = attack.Bonus is { } bonus ? $", ({DefinitionLiterals.Number(bonus.Power)}, {DefinitionLiterals.Number(bonus.Toughness)})" : "";
        if (attack.GrantedKeywordName is { } keyword) kwargs += $", keyword: new AbilityDef.Keyword({DefinitionLiterals.Literal(keyword)})";
        return AbilitySourceCall.Needing(
            $"WithAbility(RuleEffects.StaticForbidsAttack({selector},\n            {EffectDef.ForbidAttack.KindsSource(rule.Attacked)}, {condition}, AttackProtection.You{kwargs}))",
            ["Majik.Core.Effects", "Majik.Core.Layers", .. writer.Namespaces]);
    }
}
