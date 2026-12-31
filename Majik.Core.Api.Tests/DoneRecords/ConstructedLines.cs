using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>Joins claims about printed occurrences to operations retained by a named deck build.</summary>
internal static class ConstructedLines
{
    internal static readonly ILookup<string, WholeLineFamily> CitationReaders = FamilyRegistry.LineFamilies
        .SelectMany(family => family.CitationNames.Select(name => (name, family)))
        .ToLookup(entry => entry.name, entry => entry.family, StringComparer.Ordinal);

    internal static string Route(ICard card, CardEntity canonical) =>
        ConstructionAudit.Current?.RouteOf(card) is "definition"
            ? GeneratedCardInventory.Contains(canonical.Name) ? "generated definition" : "hand-authored definition"
            : ConstructionAudit.Current?.RouteOf(card) ?? "unobserved build";

    internal static IReadOnlyList<string> Check(CardEntity row, Card card, CardRecord record,
        IReadOnlyList<ActivatedAbility>? retained = null, CardEntity? canonical = null,
        Action<PrintedLine, CardRecordLine, int, ReplayLine>? compared = null, ICollection<IAbility>? consumed = null,
        Func<SpellDefinition?>? resolveSpell = null)
    {
        var problems = new List<string>();
        var lines = PrintedLines.Of(row);
        var route = Route(card, canonical ?? row);
        if (record.Card != row.Name || record.TextHash != CardRecords.TextHash(row))
            Report(lines[0], "", "record name or printed hash is stale");

        foreach (var unexpected in record.Lines.Where(line => line.Line < 0 || line.Line >= lines.Count))
            problems.Add($"{row.Name} ({route}) line {unexpected.Line} [{unexpected.Text}]: unexpected record row");
        foreach (var extra in record.Lines.Skip(lines.Count).Where(line => line.Line >= 0 && line.Line < lines.Count))
            Report(lines[extra.Line], "", "duplicate record row");

        Dictionary<ActivationSlot, Queue<ActivatedAbility>>? installed = null;
        var station = StationActivationInstallations.Open(row, card);
        Dictionary<(WholeLineFamily Family, string Text, LineSection Section, PrintedParagraphContext Context, string Citation), ClaimProjection>? projections = null;
        var checkedSpell = false;
        // CR 608.2c: several paragraphs make one spell, so the installed instruction is all of them.
        var composed = card.Definition is { Faces.Count: 1 }
            ? ConstructedDefinitionComparison.ReadComposedSpell(row, lines, record) : null;
        var paragraphs = new int[row.Faces.Count + 1];
        for (var position = 0; position < lines.Count; position++)
        {
            var line = lines[position];
            var face = FaceOf(row, line.Face);
            var paragraph = new FaceParagraph(position == 0 || face < 0 ? 0 : ++paragraphs[face], line.Text);
            if (position >= record.Lines.Count || record.Lines[position] is not { IsProved: true } claim
                || claim.Line != line.Number || claim.Text != line.RecordText)
            {
                Report(line, "", "expected one matching, proved record row in printed order");
                continue;
            }
            if (position == 0) continue;
            var stationCount = station?.Check(line.Number, claim, consumed, problems) ?? 0;
            IReadOnlyList<ActivatedAbilityDef>? proved = null;
            foreach (var citation in claim.ProvedBy)
            {
                if (!citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)) continue;
                var open = citation.IndexOf('(');
                var readers = open > CardRecords.FamilyProofPrefix.Length
                    ? CitationReaders[citation[CardRecords.FamilyProofPrefix.Length..open]] : [];
                var matched = false;
                foreach (var family in readers)
                {
                    // A reader resolves wording. Each occurrence still consumes
                    // its own operation, even when its reading can be reused.
                    projections ??= [];
                    var key = (family, claim.Text, line.Section, line.Context, citation);
                    if (!projections.TryGetValue(key, out var projection))
                    {
                        projection = ReadClaim(family, row, line, claim.Text, citation);
                        projections.Add(key, projection);
                    }
                    if (!projection.Exact) continue;
                    matched = true;
                    if (resolveSpell is not null && ComparesSpell(family))
                    {
                        if (checkedSpell && composed is null)
                            Report(line, citation, "another occurrence already uses the single installed spell instruction");
                        else if (projection.Spell is not { } spell)
                            Report(line, citation, "the spell reading does not round trip to a spell");
                        else if (SpellDifference(composed ?? spell, resolveSpell()) is { } difference)
                            Report(line, citation, difference);
                        checkedSpell = true;
                    }
                    if (projection.Activations is not { } activations)
                    {
                        Report(line, citation, "the activation reading does not round trip");
                        continue;
                    }
                    if (activations.Length == 0) continue;
                    if (proved is not null)
                    {
                        if (!proved.SequenceEqual(activations))
                            Report(line, citation, "the proofs describe different operations for one occurrence");
                        continue;
                    }
                    proved = activations;
                    installed ??= Index(card, retained);
                    for (var i = 0; i < activations.Length; i++)
                    {
                        var expected = activations[i];
                        if (Match(installed, face, paragraph, line.Section, expected, consumed) is { } difference)
                            Report(line, citation, $"activation {i + 1}: {difference}; expected {expected}");
                    }
                }
                if (!matched) Report(line, citation, "citation does not read this printed occurrence");
            }
            compared?.Invoke(line, claim, stationCount + (proved?.Count ?? 0),
                new ReplayLine(line.Number, line.RecordText, Math.Max(face, 0), paragraph, claim.ProvedBy,
                    LevelBand: LevelerSections.HasBand(line) ? LevelerSections.BoundsOf(line.Section.Label) : null));
        }
        station?.CheckUnmatched(problems);
        return problems;

        void Report(PrintedLine line, string citation, string detail) =>
            problems.Add($"{row.Name} ({route}, face {line.Face ?? row.Name}, {line.Section}) " +
                $"line {line.Number} [{line.RecordText}] {citation}: {detail}");
    }

    private static ClaimProjection ReadClaim(WholeLineFamily family, CardEntity row, PrintedLine line, string text, string citation)
    {
        if (family.ReadCited(row, line, citation) is not { } reading) return default;
        var (abilities, spell) = DefinitionGenerator.DefineReading(row, line, family, reading);
        // A face of an adventurer card is read alone, so its reading renders the face's text without its name.
        if (row.Layout == "adventure") text = line.Text;
        if (abilities.Count == 0)
            return new(true, [], spell is not null && ComparesSpell(family)
                && family.Uncite(citation, row, line) == reading && family.TryRender(reading) == text ? spell : null);
        var activations = abilities.Select(ActivationOf).OfType<ActivatedAbilityDef>().ToArray();
        return activations.Length == 0 || family.Uncite(citation, row, line) == reading && family.TryRender(reading) == text
            ? new(true, activations)
            : new(true, null);
    }

    private static bool ComparesSpell(WholeLineFamily family) =>
        family is TargetedDamageFamily or GroupRemovalFamily or GroupDamageFamily or CreaturePowerDamageFamily;

    private readonly record struct ClaimProjection(bool Exact, ActivatedAbilityDef[]? Activations, SpellDef? Spell = null);

    internal static string? SpellDifference(SpellDef expected, SpellDefinition? installed)
    {
        if (installed is null) return "no installed spell definition";
        if (installed.Effect != expected.Effect) return $"installed spell effect differs from {expected.Effect}";
        // X is announced only for an instruction that reads it: a group of "mana value X or less" (CR 107.3a).
        var readsX = expected.Effect.ReadsAnnouncedX;
        if (installed.HasVariableX != readsX || installed.Modes.Count != 0) return "the spell has modes, or an X its instruction does not read";
        return installed.TargetRequests.SequenceEqual(expected.Targets.Select(spec =>
            expected.Effect is EffectDef.DealDamage { Dealer: Affected.Target, Amount: QuantityDef.TargetPower }
                ? TargetRequest.For(spec, expected.Effect) : TargetRequest.For(spec, expected.Effect.Intent)))
            ? null : "installed spell target requests differ from the printed instruction";
    }

    internal static int FaceOf(CardEntity row, string? face)
    {
        if (face is null) return 0;
        for (var i = 0; i < row.Faces.Count; i++)
            if (row.Faces[i].Name == face) return i;
        return -1;
    }

    internal static string? Match(Dictionary<ActivationSlot, Queue<ActivatedAbility>> installed,
        int face, FaceParagraph paragraph, LineSection section, ActivatedAbilityDef expected,
        ICollection<IAbility>? consumed = null)
    {
        SectionGate? gate;
        switch (section.Kind)
        {
            case SectionKind.None:
                gate = null;
                break;
            case SectionKind.ClassLevel when int.TryParse(section.Label, CultureInfo.InvariantCulture, out var level):
                gate = SectionGate.AtLevel(level);
                break;
            case SectionKind.Case when section.Label == "Solved":
                gate = SectionGate.WhileSolved;
                break;
            default:
                return $"no activation registration can establish the {section} gate";
        }
        var key = new ActivationSlot(face, gate, paragraph, Semantic(expected));
        var found = Consume(installed, key, consumed, out var difference)
            || Consume(installed, key with { Paragraph = null }, consumed, out difference, difference);
        return found ? null : difference ?? "missing installed occurrence";
    }

    private static ActivatedAbilityDef? ActivationOf(AbilityDef ability) => ability switch
    {
        ActivatedAbilityDef activation => activation,
        MaxSpeedDef { Abilities: [ActivatedAbilityDef activation] } => activation with { MaxSpeed = true },
        _ => null,
    };

    private static ActivatedAbilityDef Semantic(ActivatedAbilityDef definition) =>
        definition.SourceParagraph is null ? definition : definition with { SourceParagraph = null };

    internal readonly record struct ActivationSlot(int Face, SectionGate? Gate, FaceParagraph? Paragraph,
        ActivatedAbilityDef Operation, int? StationCounters = null);

    internal static Dictionary<ActivationSlot, Queue<ActivatedAbility>> Index(Card card,
        IReadOnlyList<ActivatedAbility>? retained = null, StationSections? station = null)
    {
        var slots = new Dictionary<ActivationSlot, Queue<ActivatedAbility>>();
        foreach (var (registration, ability, grant) in Own(card,
                     (IReadOnlyList<IAbility>?)retained ?? card.AbilitiesOfEveryFace, includeStation: station is not null))
        {
            if (InstalledActivation.DefinitionOf(ability) is not { } operation) continue;
            ActivationSlot slot;
            if (station is not null)
            {
                if (grant?.ChargeThreshold is not int counters || operation.MaxSpeed
                    || !LiveBinding.Same(AbilityCondition.ChargeCounters(counters, station.BoxOf(counters) is not null)
                        .Grant(ability, grant.Text), grant)) continue;
                slot = StationSlot(counters, operation);
            }
            else
            {
                if (grant is not null && !operation.MaxSpeed) operation = operation with { MaxSpeed = true };
                if (operation.MaxSpeed != (grant is not null)) continue;
                var face = card.OnPrintedFace(registration, 1, out var paragraph) ? 1 : 0;
                if (face == 0) card.OnPrintedFace(registration, 0, out paragraph);
                slot = new ActivationSlot(face, card.PrintedSectionGate(registration), paragraph, Semantic(operation));
            }
            if (!slots.TryGetValue(slot, out var entries))
                slots.Add(slot, entries = new Queue<ActivatedAbility>());
            entries.Enqueue(ability);
        }
        return slots;
    }

    /// <summary>The card's own activated registrations, including the children of printed symbols when audited.</summary>
    internal static IEnumerable<(IAbility Registration, ActivatedAbility Ability, ConditionalSelfGrant? Grant)> Own(
        Card card, IReadOnlyList<IAbility> registrations, bool includeStation = false, bool includeLevelBands = false)
    {
        var seen = new HashSet<IAbility>(ReferenceEqualityComparer.Instance);
        foreach (var registration in registrations)
        {
            var grant = registration as ConditionalSelfGrant;
            var ability = (grant?.Ability ?? registration) as ActivatedAbility;
            if (ability is null || !ReferenceEquals(ability.Source, card) || !ReferenceEquals(ability.Controller, card.Owner)
                || ability.GrantedFrom is not null || ability.ActivatedFromId is not null
                || ability.RequiresAttachment != (grant is not null)) continue;
            if (grant is not null && !Keywords.SpeedRules.IsMaxSpeedGrant(grant)
                && !(includeStation && PrintedAbilities.IsStationGrant(card, grant))
                && !(includeLevelBands && LevelBandOf(grant) is not null)) continue;
            if (!seen.Add(ability)) continue;
            yield return (registration, ability, grant);
        }
    }

    // CR 711.2b: a printed level symbol installs its own ability, gated by an inclusive level-counter range.
    internal static (int Min, int Max)? LevelBandOf(ConditionalSelfGrant? grant) =>
        grant is { IsUnderOwnSymbol: true, ConditionFilter: ObjectFilter.SourceCounters range } && range.Kind == CounterType.Level
            ? (range.Min, range.Max) : null;

    // StationSections describes one printed face. The threshold scopes each child of the joined symbol.
    private static ActivationSlot StationSlot(int counters, ActivatedAbilityDef operation) =>
        new(0, null, null, Semantic(operation), counters);

    internal static string? MatchStation(Dictionary<ActivationSlot, Queue<ActivatedAbility>> installed,
        int counters, ActivatedAbilityDef expected, ICollection<IAbility>? consumed) =>
        Consume(installed, StationSlot(counters, expected), consumed, out var difference)
            ? null : difference ?? "missing installed occurrence";

    private static bool Consume(Dictionary<ActivationSlot, Queue<ActivatedAbility>> installed,
        ActivationSlot key, ICollection<IAbility>? consumed, out string? difference, string? prior = null)
    {
        difference = prior;
        if (!installed.TryGetValue(key, out var entries)) return false;
        while (entries.TryDequeue(out var live))
        {
            difference = InstalledActivation.Difference(key.Operation, live);
            if (difference is not null) continue;
            consumed?.Add(live);
            return true;
        }
        return false;
    }
}
