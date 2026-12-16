using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c, 509.1b, 604.1 and 611.3a. A static ability forbids a live group from attacking,
/// blocking, or being blocked. It can also restrict its current host (CR 303.4).
/// Each clause is checked at declaration after the layers (CR 613.11).</summary>
public sealed class StaticCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-combat-restriction";
    private const string Verb = " can't ";
    private const string ExceptBy = "be blocked except by ";
    private static readonly string[] AttachedExceptions = ["Walls", "artifact creatures and/or white creatures"];
    private static readonly Selector CreatureHost = Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature));

    private static readonly (string Text, CombatRestriction[] Restrictions)[] Clauses =
    [
        ("block", [CombatRestriction.CannotBlock]),
        ("be blocked", [CombatRestriction.CannotBeBlocked]),
        ("attack or block", [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock]),
    ];

    public StaticCombatRestrictionFamily() : base(FamilyName,
        "CR 109.5", "CR 508.1c", "CR 509.1b", "CR 604.1", "CR 611.3a", "CR 613.1f", "CR 613.11")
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
        if (card is null || !text.Contains(Verb, StringComparison.Ordinal) || !LineText.HasOneFace(card)
            || card.Faces.Count != 0 || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var bare = LineText.Bare(text);
        var split = bare.IndexOf(Verb, StringComparison.Ordinal);
        if (split <= 0 || !bare.EndsWith('.')) return null;
        var subject = bare[..split];
        if (IsHost(subject) && !HasAttachmentType(card, subject)) return null;
        var reading = new LineReading(Name, $"{subject};{bare[(split + Verb.Length)..^1]}");
        return PrintLine(reading) == bare && PrintedLines.Of(card).Where(line => line.Text == bare)
            .All(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None }) ? reading : null;
    }

    private static bool IsHost(string subject) => subject is "Enchanted creature" or "Equipped creature";

    private static bool HasAttachmentType(CardEntity card, string subject)
    {
        var types = TypeLineParser.Parse(card.TypeLine).Subtypes;
        return subject == "Equipped creature" ? types.Contains(CardSubtype.Equipment)
            // The restriction on a Licid is dormant until it has a host. It does not grant enchant.
            : types.Contains(CardSubtype.Aura) || types.Contains(CardSubtype.Licid);
    }

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading) is { } parsed ? $"{parsed.Subject}{Verb}{parsed.Clause}." : null;

    private static (string Subject, string Clause, FrameDef Frame)? Parse(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0) return null;
        var subject = reading.Parameters[..split];
        var clause = reading.Parameters[(split + 1)..];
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
        if (groupRules is null || AffectedGroupFamily.ReadDeclarationGroup(subject) is not { } selector
            || AffectedGroupFamily.PrintDeclarationGroup(selector.Filter) is not { Length: > 0 } printed
            || TargetSpecSource.WriteFilter(selector.Filter) is null) return null;
        return ($"{char.ToUpperInvariant(printed[0])}{printed[1..]}", clause, RuleEffects.StaticCombatRestrictions(selector, groupRules));
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(parsed.Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        const string host = "Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature))";
        if (ability is RuleEffects.BlockPairRule pair && pair.Definition.Affects == CreatureHost)
        {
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

        if (ability is not RuleEffects.StaticCombatRule frame) return null;
        var selectorSource = frame.Affects == CreatureHost ? host : WriteGroupSelector(frame.Affects);
        if (selectorSource is null) return null;

        foreach (var (_, restrictions) in Clauses)
        {
            if (!frame.Changes.SequenceEqual(restrictions.Select(RuleEffects.ChangeFor))) continue;
            var args = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
            return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticCombatRestrictions({selectorSource}, {args}))",
                "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
        }
        return null;
    }

    private static string? WriteGroupSelector(Selector selector) =>
        selector is ZoneSelector { Zone: ZoneType.Battlefield } zone
        && AffectedGroupFamily.PrintDeclarationGroup(zone.Filter) is { } subject
        && AffectedGroupFamily.ReadDeclarationGroup(subject) == zone
        && TargetSpecSource.WriteFilter(zone.Filter) is { } filter ? $"Selector.Permanents({filter})" : null;

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains(Verb, StringComparison.Ordinal)) return;
        var family = new StaticCombatRestrictionFamily();
        foreach (var line in LineSplitter.Lines(text))
        {
            if (line.Section.Kind != SectionKind.None || line.IsModal || family.ReadLine(line.Text, entity) is not { } reading) continue;
            var frame = Parse(reading)!.Value.Frame;
            frame.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
