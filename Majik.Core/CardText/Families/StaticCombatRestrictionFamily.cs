using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c, 509.1b, 604.1 and 611.3a. A static ability forbids a live group from attacking,
/// blocking, or being blocked. Each clause is checked at declaration after the layers (CR 613.11).</summary>
public sealed class StaticCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-combat-restriction";
    private const string Verb = " can't ";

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
        var reading = new LineReading(Name, $"{bare[..split]};{bare[(split + Verb.Length)..^1]}");
        return PrintLine(reading) == bare && PrintedLines.Of(card).Where(line => line.Text == bare)
            .All(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None }) ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) => Parse(reading) is { } parsed
        && AffectedGroupFamily.PrintDeclarationGroup(parsed.Selector.Filter) is { Length: > 0 } subject
        ? $"{char.ToUpperInvariant(subject[0])}{subject[1..]}{Verb}{parsed.Clause}." : null;

    private static (ZoneSelector Selector, string Clause, CombatRestriction[] Restrictions)? Parse(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        var split = reading.Parameters.IndexOf(';');
        if (split <= 0) return null;
        var clause = reading.Parameters[(split + 1)..];
        var restrictions = Clauses.FirstOrDefault(c => c.Text == clause).Restrictions;
        var subject = reading.Parameters[..split];
        if (restrictions is null || AffectedGroupFamily.ReadDeclarationGroup(subject) is not { } selector
            || TargetSpecSource.WriteFilter(selector.Filter) is null) return null;
        return (selector, clause, restrictions);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(RuleEffects.StaticCombatRestrictions(parsed.Selector, parsed.Restrictions)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.StaticCombatRule { Affects: ZoneSelector { Zone: ZoneType.Battlefield } selector } frame
            || AffectedGroupFamily.PrintDeclarationGroup(selector.Filter) is not { } subject
            || AffectedGroupFamily.ReadDeclarationGroup(subject) != selector
            || TargetSpecSource.WriteFilter(selector.Filter) is not { } filter) return null;

        foreach (var (_, restrictions) in Clauses)
        {
            if (!frame.Changes.SequenceEqual(restrictions.Select(RuleEffects.ChangeFor))) continue;
            var args = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
            return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticCombatRestrictions(Selector.Permanents({filter}), {args}))",
                "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
        }
        return null;
    }

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains(Verb, StringComparison.Ordinal)) return;
        var family = new StaticCombatRestrictionFamily();
        foreach (var line in LineSplitter.Lines(text))
        {
            if (line.Section.Kind != SectionKind.None || line.IsModal || family.ReadLine(line.Text, entity) is not { } reading) continue;
            var parsed = Parse(reading)!.Value;
            var frame = RuleEffects.StaticCombatRestrictions(parsed.Selector, parsed.Restrictions);
            frame.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
