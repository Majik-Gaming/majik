using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticCombatRestrictionFamily
{
    private const string ActivationBan = " activated abilities can't be activated";

    // CR 303.4, 602.5, 605.1a, 611.3a. Combat, untap, size and activation clauses belong to one static ability.
    private static RuleEffects.StaticCombatRule? AttachedBanFrame(string line, CardEntity? card = null)
    {
        if (!line.StartsWith("Enchanted ", StringComparison.Ordinal) || !line.Contains(ActivationBan, StringComparison.Ordinal))
            return null;
        var end = line.AsSpan("Enchanted ".Length).IndexOfAny(' ', '\'') + "Enchanted ".Length;
        if (end < "Enchanted ".Length) return null;
        var subject = line[..end];
        if (StaticRuleSubject.Host(subject) is not { } host || card is not null && !StaticRuleSubject.HasAttachmentType(card, subject))
            return null;

        var excludesMana = line.EndsWith(CannotActivateFamily.ManaException + ".", StringComparison.Ordinal);
        var suffix = ActivationBan + (excludesMana ? CannotActivateFamily.ManaException : "") + ".";
        if (!line.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var body = line[end..^suffix.Length];
        var ban = new RuleChange.CantActivate(excludesMana);
        switch (body)
        {
            case "'s": return new(host, Seq.Of<RuleChange>(ban));
            case " can't attack or block, and its":
                return new(host, Seq.Of<RuleChange>(new RuleChange.CantAttack(), new RuleChange.CantBlock(), ban));
            case " can't block, and its":
                return new(host, Seq.Of<RuleChange>(new RuleChange.CantBlock(), ban));
            case " can't attack, block, or crew Vehicles, and its":
            case " can't attack, block, or crew Vehicles. Its":
                return new(host, CrewBan(ban));
            case " doesn't untap during its controller's untap step and its":
                return new(host, Seq.Of<RuleChange>(new RuleChange.CantUntapDuringStep(), ban));
        }

        const string rider = ", and its";
        if (!body.StartsWith(" gets ", StringComparison.Ordinal) || !body.EndsWith(rider, StringComparison.Ordinal))
            return null;
        var bonus = body[1..^rider.Length];
        var match = StaticClause.MatchGroupBonus(subject + " " + bonus + ".");
        if (StaticClause.ReadGroupParts(match) is not { Size: { } size, Keywords.IsEmpty: true }
            || StaticClause.PrintBonus(size.ToString(), [], plural: false) != bonus) return null;
        return new(host, Seq.Of<RuleChange>(ban), Seq.Of<LayerPart>(size.LayerPart()));
    }

    private static Seq<RuleChange> CrewBan(RuleChange.CantActivate ban) =>
        Seq.Of<RuleChange>(new RuleChange.CantAttack(), new RuleChange.CantBlock(), new RuleChange.CantCrew(), ban);
}
