using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticCombatRestrictionFamily
{
    private const string Declaration = "declaration ";
    private const string Permission = " can attack as though ";
    private const string If = " if ";
    private const string Unless = " unless ";

    private static bool HasDeclarationWords(string text) =>
        text.Contains(Restriction, StringComparison.Ordinal) || text.Contains(Permission, StringComparison.Ordinal)
        || text.Contains(EachCombat, StringComparison.Ordinal)
        || text.Contains(" able to block ", StringComparison.Ordinal) && text.Contains(" do so.", StringComparison.Ordinal);

    private static RuleEffects.StaticCombatRule? DeclarationFrame(string line, CardEntity? card = null)
    {
        if (!line.EndsWith('.') || !StaticClause.TryStripLabel(line, out var text, out _)) return null;
        if (text.EndsWith(" do so.", StringComparison.Ordinal) && StaticRequirement(text, card) is { } requirement)
            return requirement;
        foreach (var (guard, body) in StaticClause.SplitGuard(text))
            if (DeclarationBody(body, guard.Words, negate: false, card,
                first: guard.Placement is StaticClause.Placement.First or StaticClause.Placement.During) is { } guarded)
                return guarded;
        foreach (var bond in (ReadOnlySpan<string>)[If, Unless])
        {
            var split = text.LastIndexOf(bond, StringComparison.Ordinal);
            if (split > 0 && DeclarationBody(text[..split] + ".", text[(split + bond.Length)..^1],
                negate: bond == Unless, card) is { } conditional) return conditional;
        }
        return DeclarationBody(text, null, negate: false, card);
    }

    private static RuleEffects.StaticCombatRule? StaticRequirement(string text, CardEntity? card)
    {
        if (AllAble(text, null) is { } plain) return plain;
        foreach (var (guard, body) in StaticClause.SplitGuard(text))
            if (guard.Placement == StaticClause.Placement.First && AllAble(body, guard.Words) is { } conditional)
                return conditional;
        return null;

        RuleEffects.StaticCombatRule? AllAble(string sentence, string? condition)
        {
            if (DeclarationRequirementRow.ReadAllAble(sentence[..^" do so.".Length]) is not { } clause) return null;
            Selector? selector = StaticRuleSubject.Host(SliceInfo.Sentence(clause.Attacker));
            if (selector is AttachedToSelector host)
            {
                if (card is not null && !StaticRuleSubject.HasAttachmentType(card, SliceInfo.Sentence(clause.Attacker)))
                    return null;
                if (condition is not null)
                {
                    if (StaticClause.ReadAttachmentGuard(condition, clause.Attacker) is not { } guard) return null;
                    selector = Selector.AttachedToMatching(host.Filter & guard);
                }
            }
            else if (condition is null && clause.Filter is not null && clause.Attacker == "this creature"
                && (card is null || LineText.IsA(card, "Creature")))
            {
                // The unfiltered self wording already has a proof in CombatDeclarationFamily.
                selector = Selector.Source;
            }
            if (selector is null) return null;
            return new RuleEffects.StaticCombatRule(selector,
                Seq.Of<RuleChange>(new RuleChange.RequireBlock(BlockSide.Attacker, Filter: clause.Filter)));
        }
    }

    private static RuleEffects.StaticCombatRule? DeclarationBody(string body, string? when, bool negate, CardEntity? card, bool first = false)
    {
        var split = body.IndexOf(Restriction, StringComparison.Ordinal);
        if (split < 0) split = body.IndexOf(Permission, StringComparison.Ordinal);
        if (split < 0 && body.EndsWith(EachCombat + ".", StringComparison.Ordinal))
        {
            split = body.IndexOf(HostAttack + EachCombat, StringComparison.Ordinal);
            if (split < 0) split = body.IndexOf(Attack + EachCombat, StringComparison.Ordinal);
        }
        if (split < 1) return null;

        var head = body[..split];
        var words = body[(split + 1)..^1];
        var last = head.EndsWith(" and", StringComparison.Ordinal) ? head.Length - 4 : -1;
        var oxford = last > 0 && head[last - 1] == ',';
        if (oxford) last--;
        head = last > 0 ? head[..last] : head;
        var bonusHead = oxford ? head.Replace(", has ", " and has ", StringComparison.Ordinal) : head;
        var match = last < 0 ? System.Text.RegularExpressions.Match.Empty : StaticClause.MatchGroupBonus(bonusHead + ".");
        var afterRule = false;
        if (last < 0 && words.IndexOf(" and has ", StringComparison.Ordinal) is > 0 and var add)
        {
            match = StaticClause.MatchGroupBonus(head + words[(add + 4)..] + ".");
            words = words[..add];
            afterRule = true;
            if (!match.Success) return null;
        }
        if (last >= 0 && !match.Success) return null;

        var subject = match.Success ? match.Groups["subject"].Value : head;
        var name = subject == "it" && when is not null ? StaticClause.AttachmentInGuard(when) ?? AttachmentWithDefender(when) : SliceInfo.Lower(subject);
        if (name is null) return null;
        var hostWord = SliceInfo.Sentence(name);
        var host = StaticRuleSubject.Host(hostWord);
        if (host is not null && card is not null && !StaticRuleSubject.HasAttachmentType(card, hostWord)) return null;
        var each = host is null && subject.StartsWith(first ? "each " : "Each ", StringComparison.Ordinal);
        var selector = host ?? StaticRuleSubject.CombatGroup(each ? subject[5..] : subject, singular: each);
        if (selector is null || (subject == "it" && host is null) || afterRule && host is null) return null;
        if (subject != "it" && subject != (first ? name : SliceInfo.Sentence(name))
            && !each && host is not null) return null;
        var changes = StaticClause.ReadCombatRule(words, plural: host is null && !each);
        if (changes.Count == 0 || changes[0] is RuleChange.MaxBlockers) return null;

        List<LayerPart> layers = [];
        if (match.Success)
        {
            if (StaticClause.ReadGroupParts(match) is not { } parts) return null;
            var bonus = StaticClause.PrintBonus(parts.Size?.ToString(), parts.Keywords, plural: host is null && !each);
            if (bonusHead != $"{subject} {bonus}" && (!afterRule || head + " " + bonus != match.Value[..^1])) return null;
            if (parts.Size is { } size) layers.Add(size.LayerPart());
            if (!parts.Keywords.IsEmpty)
                layers.Add(new LayerPart.Abilities(AbilityChange.AddKeywords(parts.Keywords.Select(SliceInfo.Sentence).ToArray())));
        }

        const CharacteristicSet later = CharacteristicSet.Power | CharacteristicSet.Toughness | CharacteristicSet.Abilities;
        if (layers.Count > 0 && selector is ZoneSelector group && (group.Filter.Reads & later) != 0) return null;
        if (when is not null)
        {
            var filter = host is not null
                ? StaticClause.ReadAttachmentGuard(when, name, NamedQualityWords.SourceFor(when, card) is { } own ? new() { Name = own } : null)
                    ?? (when == name + " has defender" ? ObjectFilter.HasKeyword("Defender") : null)
                    ?? (when.StartsWith("its power is ", StringComparison.Ordinal) ? StaticClause.ReadDeclarationCondition(when, card) : null)
                : StaticClause.ReadDeclarationCondition(when, card) is { } condition ? new ObjectFilter.SourceMatches(condition) : null;
            if (filter is null && StaticClause.ReadCombatPlayer(when, card, forAttack: false) is { } predicate
                && changes is [RuleChange.CantBeBlocked or RuleChange.ForbidsBlock { Affected: BlockSide.Attacker }])
            {
                if (negate) predicate = !predicate;
                if (changes[0] is RuleChange.ForbidsBlock pair) predicate = pair.Other & predicate;
                return new RuleEffects.StaticCombatRule(selector,
                    Seq.Of<RuleChange>(new RuleChange.ForbidsBlock(BlockSide.Attacker, predicate)), new(layers));
            }
            if (filter is null || !LiveDefinition.SupportsStatic(filter)
                || layers.Count > 0 && (filter.Reads & later) != 0)
                return null;
            selector = selector switch
            {
                AttachedToSelector attached => Selector.AttachedToMatching(attached.Filter & (negate ? !filter : filter)),
                ZoneSelector zone => Selector.Permanents(zone.Filter & (negate ? !filter : filter)),
                _ => selector,
            };
        }

        return new RuleEffects.StaticCombatRule(selector, changes, new(layers));
    }

    private static string? AttachmentWithDefender(string guard) =>
        guard.EndsWith(" has defender", StringComparison.Ordinal) ? guard[..^" has defender".Length] : null;

    private static AbilitySourceCall? WriteDeclaration(RuleEffects.StaticCombatRule rule, string cardName)
    {
        if (rule.Affects is not (SourceSelector or AttachedToSelector or ZoneSelector { Zone: Zones.ZoneType.Battlefield })
            || rule is { Changes: [RuleChange.CantUntapDuringStep], Characteristics.Count: 0 }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var selector = rule.Affects switch
        {
            SourceSelector { Filter: ObjectFilter.AnyObject } when rule is
                { Changes: [RuleChange.RequireBlock { Affected: BlockSide.Attacker, Filter: not null }], Characteristics.Count: 0 }
                => "Selector.Source",
            AttachedToSelector host when writer.Filter(host.Filter) is { } filter => $"Selector.AttachedToMatching({filter})",
            ZoneSelector zone when writer.Filter(zone.Filter) is { } filter => $"Selector.Permanents({filter})",
            _ => null,
        };
        var rules = rule.Changes.Select(change => StaticClause.CombatSource(change, writer)).ToArray();
        if (selector is null || rules.Any(change => change is null)) return null;
        var layers = rule.Characteristics.Select(part => part switch
        {
            LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } } =>
                $"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)}))",
            LayerPart.Abilities { Change: AbilityChange.AddAbilities add } when add.Added.All(a => a is AbilityDef.Keyword { Value: null }) =>
                $"new LayerPart.Abilities(AbilityChange.AddKeywords({string.Join(", ", add.Added.Cast<AbilityDef.Keyword>().Select(keyword => DefinitionLiterals.Literal(keyword.Name)))}))",
            _ => null,
        }).ToArray();
        if (layers.Any(part => part is null)) return null;
        return AbilitySourceCall.Needing($"WithAbility(new RuleEffects.StaticCombatRule({selector}, "
            + $"Seq.Of<RuleChange>({string.Join(", ", rules)}), Seq.Of<LayerPart>({string.Join(", ", layers)})))",
            ["Majik.Core.Definitions", "Majik.Core.Effects", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }
}
