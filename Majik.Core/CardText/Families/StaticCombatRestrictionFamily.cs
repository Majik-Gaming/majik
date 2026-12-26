using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c–d, 509.1b, 604.1, 611.3a. A static ability requires a live group to attack, or forbids
/// attacking, blocking, or being blocked. It can also govern its current host (CR 303.4).
/// Each clause is checked at declaration after the layers (CR 613.11).</summary>
public sealed class StaticCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-combat-restriction";
    private const string Restriction = " can't ";
    private const string Attack = " attack ";
    private const string HostAttack = " attacks ";
    private const string EachCombat = "each combat if able";
    private const string ExceptBy = "be blocked except by ";
    private static readonly string[] AttachedExceptions = ["Walls", "artifact creatures and/or white creatures"];
    private static readonly Selector CreatureHost = StaticRuleSubject.Host("Enchanted creature")!;

    private static readonly (string Text, CombatRestriction[] Restrictions)[] Clauses =
    [
        ("block", [CombatRestriction.CannotBlock]),
        ("be blocked", [CombatRestriction.CannotBeBlocked]),
        ("attack or block", [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock]),
    ];

    public StaticCombatRestrictionFamily() : base(FamilyName,
        "CR 109.5", "CR 508.1c", "CR 508.1d", "CR 509.1b", "CR 604.1", "CR 611.3a", "CR 613.1f", "CR 613.11")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6246",
            Wordings = ["an opponent"],
            Exclusions = [new(Scenario.Replacement, "CR 508.1c, 509.1b, 614.1: a declaration legality check is not an event")],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !HasRuleWords(text) || !LineText.HasOneFace(card)
            || card.Faces.Count != 0 || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var bare = LineText.Bare(text);
        var verb = bare.EndsWith(Attack + EachCombat + ".", StringComparison.Ordinal) ? Attack
            : bare.EndsWith(HostAttack + EachCombat + ".", StringComparison.Ordinal) ? HostAttack
            : Restriction;
        var split = bare.IndexOf(verb, StringComparison.Ordinal);
        if (split <= 0 || !bare.EndsWith('.')) return null;
        var subject = bare[..split];
        if (IsHost(subject) && !StaticRuleSubject.HasAttachmentType(card, subject)) return null;
        var reading = new LineReading(Name, $"{subject};{bare[(split + verb.Length)..^1]}");
        return PrintLine(reading) == bare && PrintedLines.Of(card).Where(line => line.Text == bare)
            .All(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None }) ? reading : null;
    }

    private static bool IsHost(string subject) => subject is "Enchanted creature" or "Equipped creature";

    private static bool HasRuleWords(string text) =>
        text.Contains(Restriction, StringComparison.Ordinal)
        || text.Contains(Attack + EachCombat + ".", StringComparison.Ordinal)
        || text.Contains(HostAttack + EachCombat + ".", StringComparison.Ordinal);

    private static string VerbFor(string subject, string clause) => clause != EachCombat ? Restriction
        : IsHost(subject) ? HostAttack : Attack;

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading) is { } parsed ? $"{parsed.Subject}{VerbFor(parsed.Subject, parsed.Clause)}{parsed.Clause}." : null;

    private static (string Subject, string Clause, FrameDef Frame)? Parse(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0) return null;
        var subject = reading.Parameters[..split];
        var clause = reading.Parameters[(split + 1)..];
        if (clause == EachCombat)
        {
            var group = IsHost(subject) ? CreatureHost : StaticRuleSubject.Group(subject, attackGroup: true);
            return group is null ? null : (subject, clause, RuleEffects.StaticMustAttack(group));
        }
        if (IsHost(subject))
        {
            if (subject == "Enchanted creature" && clause.StartsWith(ExceptBy, StringComparison.Ordinal)
                && AttachedExceptions.Contains(clause[ExceptBy.Length..], StringComparer.Ordinal)
                && BlockingPairFamily.Group(clause[ExceptBy.Length..], null) is { } allowed)
                return (subject, clause, RuleEffects.CantBeBlockedExceptBy(CreatureHost, allowed));
            if (subject == "Equipped creature" && clause != "be blocked") return null;
            var hostRules = Clauses.FirstOrDefault(c => c.Text == clause).Restrictions;
            return hostRules is null ? null : (subject, clause, RuleEffects.StaticCombatRestrictions(CreatureHost, hostRules));
        }

        var groupRules = Clauses.FirstOrDefault(c => c.Text == clause).Restrictions;
        return groupRules is not null && StaticRuleSubject.Group(subject) is { } selector
            ? (subject, clause, RuleEffects.StaticCombatRestrictions(selector, groupRules)) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(parsed.Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is RuleEffects.BlockPairRule pair && pair.Definition.Affects == CreatureHost)
        {
            var host = StaticRuleSubject.Write(CreatureHost);
            foreach (var phrase in AttachedExceptions)
            {
                if (BlockingPairFamily.Group(phrase, null) is not { } allowed
                    || RuleEffects.CantBeBlockedExceptBy(CreatureHost, allowed) is not RuleEffects.BlockPairRule candidate
                    || candidate.Definition != pair.Definition || TargetSpecSource.WriteFilter(allowed) is not { } filter) continue;
                return AbilitySourceCall.Needing($"WithAbility(RuleEffects.CantBeBlockedExceptBy({host}, {filter}))",
                    "Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
            }
            return null;
        }

        if (ability is not RuleEffects.StaticCombatRule frame
            || frame.Affects is AttachedToSelector && frame.Affects != CreatureHost) return null;
        var mustAttack = frame.Changes is [RuleChange.MustAttack];
        var selectorSource = StaticRuleSubject.Write(frame.Affects, attackGroup: mustAttack);
        if (selectorSource is null) return null;

        if (mustAttack)
            return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticMustAttack({selectorSource}))",
                "Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Targeting");

        foreach (var (_, restrictions) in Clauses)
        {
            if (!frame.Changes.SequenceEqual(restrictions.Select(RuleEffects.ChangeFor))) continue;
            var args = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
            return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticCombatRestrictions({selectorSource}, {args}))",
                "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
        }
        return null;
    }

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !HasRuleWords(text)) return;
        var family = new StaticCombatRestrictionFamily();
        foreach (var line in PrintedLines.Of(entity).Skip(1))
        {
            if (family.Read(entity, line) is not { } reading) continue;
            var frame = Parse(reading)!.Value.Frame;
            frame.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
