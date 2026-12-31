using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Sagas;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// #6319 — a proved line's definition, from the record's own citation (as <see cref="ConstructedTriggers"/> reads
/// it), against the card a deck builds, on every build route:
/// <list type="number">
/// <item><b>Declared</b>: a card built from a definition holds each ability record of the line, by value, once for
/// each printed occurrence (CR 113.2c).</item>
/// <item><b>Installed</b>: the engine builds what the line should have made, with
/// <see cref="DefinitionBuild.MaterializeAbilities"/> over the same live card and a host that keeps what it is handed and
/// installs nothing, so a new frame needs no list here. Each object it recorded must be one of the card's, not
/// used for another line (CR 113.7: its own, not granted).</item>
/// <item><b>Nothing left over</b>: when every mana line of the card matched, a mana ability of its own that no line
/// used fails (CR 605.1a): "{T}: Add {R}." must not match a card that makes any colour.</item>
/// </list>
/// A line another comparison claimed is not read again. The mana a basic land type gives (CR 305.6) is no printed line.
/// </summary>
internal sealed class ConstructedDefinitionComparison : IConstructedLineComparison
{
    /// <summary>The proofs whose installed object cannot be compared with a fresh one, and why. Their lines keep a
    /// declared-only check: the definition route is complete for them. (The mana a "could produce" line reads
    /// from the game is compared like any other: <see cref="LiveBinding"/> opens the read, and a line of another
    /// scope or kind fails, see <c>ACouldProduceLineOfAnotherSetOrNoneFails</c>.)</summary>
    private static readonly Dictionary<string, string> DeclaredOnly = new(StringComparer.Ordinal)
    {
        // The frame records nothing: the enchant restriction is the card's, read while it is cast and attached.
        ["enchant-creature"] = "the frame installs no object to compare",
    };

    /// <summary>The proofs whose line a named factory makes in a form the frame does not: it registers its effect as it
    /// is built, where the frame registers it for the battlefield (#6321), or it holds a price in its own form. Such a line is counted, not claimed. A mana
    /// ability that differs from the frame's only in its "can tap" check and its damage payer is another form on any
    /// old route (step 2 of #6319 generates them from the family), and cycling on one is compared by that step.</summary>
    private static readonly Dictionary<string, string> AnotherForm = new(StringComparer.Ordinal)
    {
        ["equipped-creature-gets"] = "#6321",
        ["blocking-pair"] = "#6321",
        // The hand-written reducers of #6547 step 1 hold their price in a form of their own.
        ["spell-cost-reduction"] = "#6547",
    };

    private int _compared;
    private int _declaredOnly;

    public int Order => 50;

    public void Compare(ConstructedLineBuild build, ConstructedLineReport report) => Check(build, report);

    public void Finish(ConstructedLineReport report) =>
        report.Summaries.Add($"{_compared} lines compared with their definition and the installed abilities " +
            $"({_declaredOnly} declared only)");

    private void Check(ConstructedLineBuild build, ConstructedLineReport report)
    {
        if (build.PrimaryRecord is not { } record) return;
        var (row, card) = (build.Row, build.Card);
        var lines = PrintedLines.Of(row);
        var definition = card.Definition;
        var composed = definition is { Faces.Count: 1 } ? ReadComposedSpell(row, lines, record) : null;
        var used = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var declaredPool = definition is null ? null : DeclaredPool(definition);
        var definitionRoute = build.Route.EndsWith("definition", StringComparison.Ordinal);
        var manaLines = 0;
        var manaMatched = 0;
        var leftoversUnknown = false;
        var joined = new HashSet<int>();

        for (var position = 1; position < lines.Count; position++)
        {
            var line = lines[position];
            // The activation comparison reports a row that does not match its line.
            if (position >= record.Lines.Count || record.Lines[position] is not { IsProved: true } claim
                || claim.Line != line.Number || claim.Text != line.RecordText) continue;
            var kind = OracleLines.Classify(line.Text, isInstantOrSorcery: card is Instant or Sorcery)[0].Kind;
            var isMana = kind == LineKind.Mana;
            if (isMana) manaLines++;
            if (build.IsClaimed(line.Number)) continue;

            var (abilities, spell) = ConstructedTriggers.Read(row, line, claim);
            // CR 722.2 — the definition holds one symbol for each number, with every line under it.
            if (abilities is [StationSymbolDef symbol])
            {
                if (joined.Contains(symbol.Counters))
                {
                    build.Claim(line.Number);
                    _compared++;
                    report.CountCompared($"definition, {kind}, {build.Route}");
                    continue;
                }
                joined.Add(symbol.Counters);
                abilities = [Joined(row, lines, record, symbol.Counters)];
            }
            var proofs = claim.ProvedBy.Select(ConstructedActivationComparison.ProofName).Distinct().ToArray();
            if (abilities.Count == 0 && spell is null)
            {
                if (!build.IsNotCompared(line.Number))
                    foreach (var proof in proofs) build.NotCompared(line.Number, $"{kind}, {proof} ({Item(kind)})");
                continue;
            }
            // Cycling on an old route holds its draw or its search in another form: step 2 of #6319 compares it, and the
            // trigger comparison counts it until then.
            if (!definitionRoute && abilities.Any(a => a is CyclingDef)) continue;
            var side = Math.Max(ConstructedLines.FaceOf(row, line.Face), 0);
            var gate = ConstructedTriggers.Gate(line.Section);
            if (line.Section.Kind != SectionKind.None && gate is null)
            {
                build.NotCompared(line.Number, $"{kind}, {proofs[0]} ({line.Section.Kind} section)");
                continue;
            }

            var problems = new List<string>();
            var anotherForm = false;
            if (abilities.Count > 0)
            {
                if (declaredPool is not null) Declared(abilities, declaredPool, side, gate, problems);
                var declaredOnly = proofs.FirstOrDefault(DeclaredOnly.ContainsKey);
                if (declaredOnly is not null)
                {
                    _declaredOnly++;
                    leftoversUnknown = true;
                }
                else
                {
                    var item = build.Route == "named factory"
                        ? proofs.Select(p => AnotherForm.GetValueOrDefault(p)).FirstOrDefault(i => i is not null) : null;
                    anotherForm = Installed(build, abilities, side, gate, new FaceParagraph(line.Number, line.Text),
                            used, problems, !definitionRoute, item is not null)
                        && problems.Count == 0;
                    if (anotherForm)
                    {
                        // The line stays counted as it was; one no comparison counted yet is counted here.
                        if (!build.IsNotCompared(line.Number))
                            build.NotCompared(line.Number, $"{kind}, {proofs.FirstOrDefault(AnotherForm.ContainsKey) ?? proofs[0]}, another form ({item ?? "#6319"})");
                    }
                }
            }
            if (anotherForm) continue;
            if (spell is not null && !Spell(build, report, composed ?? spell, side, problems) && abilities.Count == 0)
            {
                // CR 113.3a: the old route's spell is not the typed one yet; #6320 step 1 compares it.
                if (!build.IsNotCompared(line.Number))
                    build.NotCompared(line.Number, $"{kind}, {proofs[0]}, old route differs (#6320)");
                continue;
            }
            build.Claim(line.Number);
            _compared++;
            report.CountCompared($"definition, {kind}, {build.Route}");

            if (isMana && problems.Count == 0) manaMatched++;
            foreach (var problem in problems)
                report.Problems.Add($"{row.Name} ({build.Route}, face {line.Face ?? row.Name}, {line.Section}) " +
                    $"line {line.Number} [{line.RecordText}] {string.Join(",", claim.ProvedBy)}: {problem}");
        }

        foreach (var live in used.OfType<IAbility>()) build.Consumed.Add(live);
        if (manaLines > 0 && manaMatched == manaLines && !leftoversUnknown)
            foreach (var extra in card.AbilitiesOfEveryFace.OfType<ManaAbility>()
                .Where(a => ReferenceEquals(a.Source, card) && a.GivenBy is null && !build.Consumed.Contains(a)))
                report.Problems.Add($"{row.Name} ({build.Route}): a mana ability no printed line accounts for: {extra.ManaGenerated}");
    }

    // Every proved line under the symbol of this number, as the one record they make. A line the record does not prove is
    // left out, so the definition's symbol then differs from it.
    private static StationSymbolDef Joined(CardEntity row, IReadOnlyList<PrintedLine> lines, CardRecord record, int counters)
    {
        var symbols = lines.Zip(record.Lines).Where(pair => pair.Second.IsProved && pair.First.Number > 0)
            .SelectMany(pair => ConstructedTriggers.Read(row, pair.First, pair.Second).Abilities.OfType<StationSymbolDef>())
            .Where(symbol => symbol.Counters == counters).ToList();
        return symbols[0] with { Abilities = new Seq<AbilityDef>(symbols.SelectMany(symbol => symbol.Abilities)) };
    }

    private static string Item(LineKind kind) => kind switch
    {
        LineKind.Activated or LineKind.Mana or LineKind.Loyalty => "#6319",
        LineKind.SpellText => "#6320",
        _ => "#6321",
    };

    // CR 113.2c: each printed occurrence holds its own record. A section's lines are held under its gate.
    private static void Declared(List<AbilityDef> expected, List<DeclaredAbility> pool, int side, SectionGate? gate,
        List<string> problems)
    {
        foreach (var ability in expected)
        {
            var semantic = Semantic(ability);
            var found = pool.Find(entry => !entry.Used && entry.Face == side && entry.Gate == gate && entry.Ability == semantic);
            if (found is null) problems.Add($"not declared: the definition has no (further) {ability}");
            else found.Used = true;
        }
    }

    private static List<DeclaredAbility> DeclaredPool(CardDefinition definition)
    {
        var pool = new List<DeclaredAbility>();
        for (var face = 0; face < definition.Faces.Count; face++)
            Add(face, null, definition.Faces[face].Abilities);
        return pool;

        void Add(int face, SectionGate? gate, IEnumerable<AbilityDef> abilities)
        {
            foreach (var ability in abilities)
            {
                switch (ability)
                {
                    case ClassLevelDef level:
                        pool.Add(new(face, gate, Semantic(level)));
                        Add(face, SectionGate.AtLevel(level.Level), level.Abilities);
                        break;
                    case CaseSolvedDef solved:
                        pool.Add(new(face, gate, Semantic(solved)));
                        Add(face, SectionGate.WhileSolved, solved.Abilities);
                        break;
                    default:
                        pool.Add(new(face, gate, Semantic(ability)));
                        break;
                }
            }
        }
    }

    private static AbilityDef Semantic(AbilityDef ability) => ability is FrameDef { SourceParagraph: not null } frame
        ? frame with { SourceParagraph = null } : ability;

    private sealed class DeclaredAbility(int face, SectionGate? gate, AbilityDef ability)
    {
        internal int Face { get; } = face;
        internal SectionGate? Gate { get; } = gate;
        internal AbilityDef Ability { get; } = ability;
        internal bool Used { get; set; }
    }

    /// <returns>Whether an old route made the line in another form (see <see cref="AnotherForm"/>).</returns>
    private static bool Installed(ConstructedLineBuild build, List<AbilityDef> abilities, int side, SectionGate? gate,
        FaceParagraph paragraph, HashSet<object> used, List<string> problems, bool oldRoute, bool staticForms)
    {
        var anotherForm = false;
        var (row, card) = (build.Row, build.Card);
        var recording = new RecordingHost();
        var services = build.Seat.Game!.Services;
        var before = (card.AbilitiesOfEveryFace.Count, services.Replacements.Count, card.BattlefieldRegistrationCount);
        var printed = card.Definition?.Faces[side].Printed
            ?? SeedFaces.Printed(side < row.Faces.Count ? row.Faces[side] : SeedFaces.RowFace(row));
        try
        {
            var context = new FrameBuildContext(card, new CardBuildContext(build.Seat, row, services), side, recording);
            DefinitionBuild.MaterializeAbilities(card.Definition ?? CardDefinition.Land(row.Name).Build(), printed,
                new Seq<AbilityDef>(abilities), context, build.Seat, markers: true);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException)
        {
            problems.Add($"the engine cannot build this line from its definition: {e.Message}");
            return false;
        }
        // The host installs nothing: a frame that reached past it would change the card the check reads.
        if (before != (card.AbilitiesOfEveryFace.Count, services.Replacements.Count, card.BattlefieldRegistrationCount))
            problems.Add("building the expected objects changed the card, its replacements or its registrations");

        var bindings = recording.Registrations.Count == 0 ? null
            : new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach (var expected in recording.Abilities.Where(a => a is not ManaAbility { GivenBy: not null }))
        {
            var candidates = card.AbilitiesOfEveryFace.Where(a => !used.Contains(a) && !build.Consumed.Contains(a)
                && ConstructedTriggers.FaceOfAbility(card, a) == side && card.PrintedSectionGate(a) == gate
                && Same(card, expected, a, paragraph));
            IAbility? live = null;
            foreach (var candidate in candidates)
            {
                live ??= candidate;
                // Text binders can attach identical static markers in family order (CR 113.2c).
                if (bindings is null || card.OnPrintedFace(candidate, side, out var printedParagraph) && printedParagraph == paragraph)
                {
                    live = candidate;
                    break;
                }
            }
            if (live is null && oldRoute && expected is ManaAbility mana
                && card.AbilitiesOfEveryFace.OfType<ManaAbility>().FirstOrDefault(a => !used.Contains(a) && !build.Consumed.Contains(a)
                    && ConstructedTriggers.FaceOfAbility(card, a) == side && card.PrintedSectionGate(a) == gate
                    && a.GivenBy is null && LiveBinding.SameWithoutManaChecks(mana, a)) is { } form)
            {
                used.Add(form);
                anotherForm = true;
            }
            else if (live is null && staticForms) anotherForm = true;
            else if (live is null) problems.Add($"not installed: {Describe(expected)}");
            else
            {
                used.Add(live);
                bindings?.Add(expected, live);
            }
        }
        foreach (var replacement in recording.Replacements)
            if (!replacement.Install(services.Replacements, card, side, used))
                problems.Add($"not installed: the replacement {replacement.Describe()}");
        foreach (var register in recording.Registrations)
        {
            var live = card.BattlefieldRegistrationsMade.FirstOrDefault(entry => !entry.Given && !used.Contains(entry)
                && entry.Zone == register.Zone && (entry.FaceOrdinal is null || entry.FaceOrdinal == side)
                && LiveBinding.SameRegistration(register.Register, entry.Register, bindings!));
            if (live is null && staticForms) anotherForm = true;
            else if (live is null) problems.Add($"not installed: a {register.Zone.ToString().ToLowerInvariant()} registration of the line");
            else used.Add(live);
        }
        return anotherForm;
    }

    private static bool Same(Card card, IAbility expected, IAbility live, FaceParagraph paragraph)
    {
        if (expected.GetType() != live.GetType()) return false;
        return (expected, live) switch
        {
            (KeywordAbility marker, KeywordAbility installed) =>
                string.Equals(marker.Keyword, installed.Keyword, StringComparison.OrdinalIgnoreCase) && marker.Arg == installed.Arg
                && ReferenceEquals(installed.Source, card) && ReferenceEquals(installed.Controller, card.Owner),
            // A triggered mana ability has no trigger definition: what it watches and adds is compared (CR 605.1b).
            (TappedForManaAbility watcher, TappedForManaAbility installed) => watcher.Watched is not null
                && watcher.Watched.Equals(installed.Watched)
                && ReferenceEquals(installed.Source, card) && ReferenceEquals(installed.Controller, card.Owner),
            // It holds only its source: the color it reads is the one chosen as that source entered (CR 607.2d).
            (ManaAddedAbility, ManaAddedAbility installed) =>
                ReferenceEquals(installed.Source, card) && ReferenceEquals(installed.Controller, card.Owner),
            (TriggeredAbility trigger, TriggeredAbility installed) => LiveBinding.Difference(trigger, installed) is null,
            (ConditionalSelfGrant { IsUnderOwnSymbol: true, Ability: TriggeredAbility } grant, ConditionalSelfGrant installed)
                when grant.ChargeThreshold is not null || Keywords.SpeedRules.IsMaxSpeedGrant(grant) =>
                LiveBinding.SameConditionalTriggerGrant(grant, installed),
            // CR 702.155: read ahead holds nothing, so the one on the card's face is the one the line declares.
            (ReadAhead, ReadAhead) => true,
            // CR 601.2f: a text binder notes the printed line its cost came from. The note is not part of the price, but it
            // must name this line, so a cost read from another line never stands in for this one.
            (CostModifierAbility cost, CostModifierAbility installed) =>
                (installed.Definition.SourceParagraph is not { } source || source.Number == paragraph.Number)
                && LiveBinding.Same(cost.Definition with { SourceParagraph = null }, installed.Definition with { SourceParagraph = null }),
            _ => LiveBinding.Same(expected, live),
        };
    }

    private static string Describe(IAbility ability) => ability switch
    {
        ManaAbility mana => $"mana ability {mana.ManaGenerated}",
        ActivatedAbility activated => $"activated ability {activated.Definition?.ToString() ?? activated.GetType().Name}",
        _ => ability.GetType().Name,
    };

    // CR 113.3a, 608.2c — the proved spell paragraphs describe one spell's ordered steps.
    // Read each step from its own citation so a drop, reversal, duplicate or extra target fails against the built spell.
    internal static SpellDef? ReadComposedSpell(CardEntity row, IReadOnlyList<PrintedLine> lines, CardRecord record)
    {
        if (lines.Count != record.Lines.Count) return null;
        var paragraphs = new List<(PrintedLine Line, LineReading Reading, SpellDef Spell)>();
        foreach (var (line, proof) in lines.Zip(record.Lines))
        {
            if (line.Number == 0 || !proof.IsProved || proof.Line != line.Number || proof.Text != line.RecordText) continue;
            if (ConstructedTriggers.SpellReading(row, line, proof) is { } read) paragraphs.Add((line, read.Reading, read.Spell));
        }
        if (paragraphs.Count < 2) return null;

        var pair = lines is [_, var first, var second] && paragraphs is [var left, var right]
            && LineText.IsUnconditional(first) && LineText.IsUnconditional(second)
            ? DefinitionGenerator.ComposeSpellParagraphs(left.Spell, right.Spell) : null;
        return pair ?? SpellParagraphs.Compose(row, [.. paragraphs.Select(p => (p.Reading, p.Spell))], FamilyRegistry.LineFamilies);
    }

    // CR 113.3a — a spell ability is the spell's own instruction. A card built from a definition holds the record;
    // any other route is compared with the spell it installs, and a difference there is #6320's, not a failure.
    private static bool Spell(ConstructedLineBuild build, ConstructedLineReport report, SpellDef spell, int side,
        List<string> problems)
    {
        if (build.Card.Definition is { } definition)
        {
            if (definition.Faces[side].Spell != spell) problems.Add("not declared: the definition's spell ability is another");
            if (definition.HasSplitSpellFaces)
            {
                var half = side == 0 ? SplitCardCast.Half.Left : SplitCardCast.Half.Right;
                var reference = SplitCards.HalfReference(build.Card, half);
                var gameServices = build.Seat.Game!.Services;
                var resolved = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, gameServices)!
                    (reference, build.Seat, gameServices.Stack);
                if (resolved is null || resolved.Effect != spell.Effect
                    || !resolved.TargetRequests.Select(request => request.Spec).SequenceEqual(spell.Targets))
                    problems.Add("the split half resolves to another spell instruction");
            }
            return true;
        }
        var services = build.Seat.Game!.Services;
        var installed = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, services)!
            (build.Card, build.Seat, services.Stack);
        if (ConstructedLines.SpellDifference(spell, installed) is not null) return false;
        report.CountCompared("spell: installed");
        return true;
    }

    /// <summary>Keeps what the frames of a line hand it and installs nothing.</summary>
    private sealed class RecordingHost : IFrameHost
    {
        internal List<IAbility> Abilities { get; } = [];
        internal List<IRecordedReplacement> Replacements { get; } = [];
        internal List<(ZoneType Zone, Func<Action> Register)> Registrations { get; } = [];

        public void Add(IAbility ability) => Abilities.Add(ability);

        public void Replace<TIntent>(IReplacementEffect<TIntent> replacement, IAbility? requirement) where TIntent : class =>
            Replacements.Add(new Recorded<TIntent>(replacement));

        public void WhileInZone(ZoneType zone, Func<Action> register) => Registrations.Add((zone, register));
    }

    private interface IRecordedReplacement
    {
        bool Install(ReplacementBus bus, Card card, int face, HashSet<object> used);

        string Describe();
    }

    // CR 614.12: the replacement is the card's own, on the face the line is printed on.
    private sealed class Recorded<TIntent>(IReplacementEffect<TIntent> expected) : IRecordedReplacement where TIntent : class
    {
        public bool Install(ReplacementBus bus, Card card, int face, HashSet<object> used)
        {
            foreach (var live in bus.Registered<TIntent>())
            {
                if (used.Contains(live) || !ReferenceEquals(bus.MadeFor(live), card)) continue;
                var inner = live is FaceReplacement<TIntent> wrapped
                    ? wrapped.FaceOrdinal == face && ReferenceEquals(wrapped.Source, card) ? wrapped.Inner : null
                    // Single-face legacy factories register the callback directly (CR 614.12).
                    : face == 0 ? live : null;
                if (inner is null || !LiveBinding.Same(expected, inner)) continue;
                used.Add(live);
                return true;
            }
            return false;
        }

        public string Describe() => expected.Tag?.ToString() ?? expected.GetType().Name;
    }
}
