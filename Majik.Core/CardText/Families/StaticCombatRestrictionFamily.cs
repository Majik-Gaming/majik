using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c–d, 509.1b, 604.1, 611.3a. A static ability requires a live group to attack, or forbids
/// attacking, blocking, or being blocked. It can also govern its current host (CR 303.4).
/// For a pair, "by" forbids the named blockers, "except by" forbids their complement, and "block" names
/// attackers the selected blockers cannot block. Each clause is checked after the layers (CR 613.11).</summary>
public sealed class StaticCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-combat-restriction";
    private const string Restriction = " can't ";
    private const string Attack = " attack ";
    private const string HostAttack = " attacks ";
    private const string EachCombat = "each combat if able";
    private const string ExceptBy = "be blocked except by ";
    private const string By = "be blocked by ";
    private const string Block = "block ";
    private const string CrewAndActivate = "attack, block, or crew Vehicles, and its activated abilities can't be activated";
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
        var clause = bare[(split + verb.Length)..^1];
        if (verb != VerbFor(subject, clause) || FrameFor(subject, clause) is null
            || PairClause(clause) is not null && SelfReference.IsWholeReference(subject, card)) return null;
        return PrintedLines.Of(card).Where(line => line.Text == bare)
            .All(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None })
            ? new LineReading(Name, $"{subject};{clause}") : null;
    }

    private static bool HasRuleWords(string text) =>
        text.Contains(Restriction, StringComparison.Ordinal) && text.Contains("block", StringComparison.Ordinal)
        || text.Contains(Attack + EachCombat + ".", StringComparison.Ordinal)
        || text.Contains(HostAttack + EachCombat + ".", StringComparison.Ordinal);

    private static bool IsHost(string subject) => subject is "Enchanted creature" or "Equipped creature" or "Enchanted permanent";

    private static string VerbFor(string subject, string clause) => clause != EachCombat ? Restriction
        : IsHost(subject) ? HostAttack : Attack;

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading) is { } parsed ? $"{parsed.Subject}{VerbFor(parsed.Subject, parsed.Clause)}{parsed.Clause}." : null;

    // Card records separate citations with commas. Keep an Oxford-list comma within its own citation.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    private static (string Subject, string Clause, FrameDef Frame)? Parse(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0) return null;
        var subject = reading.Parameters[..split];
        var clause = reading.Parameters[(split + 1)..];
        return FrameFor(subject, clause) is { } frame ? (subject, clause, frame) : null;
    }

    internal static FrameDef? FrameFor(string subject, string clause)
    {
        if (clause == EachCombat)
        {
            var group = IsHost(subject) ? CreatureHost : StaticRuleSubject.Group(subject, attackGroup: true);
            return group is null ? null : RuleEffects.StaticMustAttack(group);
        }

        if (StaticRuleSubject.Host(subject) is { } host
            && clause is CrewAndActivate or CrewAndActivate + CannotActivateFamily.ManaException)
            return RuleEffects.AttachedCannotCrewOrActivate(host, alsoMana: clause == CrewAndActivate);
        if (subject == "Enchanted permanent") return null;

        var restrictions = Clauses.FirstOrDefault(c => c.Text == clause).Restrictions;
        var prefix = restrictions is null ? PairClause(clause) : null;
        if (prefix is null && (restrictions is null || subject == "Equipped creature" && clause != "be blocked")) return null;

        var selector = IsHost(subject) ? CreatureHost : StaticRuleSubject.Group(subject);
        if (selector is null) return null;
        if (restrictions is not null) return RuleEffects.StaticCombatRestrictions(selector, restrictions);
        if (BlockingPairFamily.DeclarationGroup(clause[prefix!.Length..]) is not { } other
            || TargetSpecSource.WriteFilter(other) is null) return null;
        return prefix switch
        {
            By => RuleEffects.CantBeBlockedBy(selector, other),
            ExceptBy => RuleEffects.CantBeBlockedExceptBy(selector, other),
            _ => RuleEffects.CantBlockCreatures(selector, other),
        };
    }

    private static string? PairClause(string clause)
    {
        if (clause.StartsWith(By, StringComparison.Ordinal)) return By;
        if (clause.StartsWith(ExceptBy, StringComparison.Ordinal)) return ExceptBy;
        return clause.StartsWith(Block, StringComparison.Ordinal) ? Block : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(parsed.Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is RuleEffects.BlockPairRule pair)
        {
            var affected = pair.Definition.Affects;
            return StaticRuleSubject.Write(affected) is { } selector
                ? BlockingPairFamily.WritePair(pair, affected, selector, cardName) : null;
        }

        if (ability is not RuleEffects.StaticCombatRule { Characteristics.Count: 0 } frame
            || frame.Affects is AttachedToSelector && frame.Affects != CreatureHost && frame.ActivationAlsoMana is null) return null;
        var mustAttack = frame.Changes is [RuleChange.MustAttack];
        var selectorSource = StaticRuleSubject.Write(frame.Affects);
        if (selectorSource is null) return null;

        if (frame.ActivationAlsoMana is { } alsoMana)
            return AbilitySourceCall.Needing(
                $"WithAbility(RuleEffects.AttachedCannotCrewOrActivate({selectorSource}, {(alsoMana ? "true" : "false")}))",
                "Majik.Core.Effects", "Majik.Core.Targeting");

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
            // A joint rule with a standing activation registration needs the full definition build context.
            if (frame is RuleEffects.StaticCombatRule { ActivationAlsoMana: not null }) continue;
            frame.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
