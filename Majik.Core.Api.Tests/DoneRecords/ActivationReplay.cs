using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>One of a card's own activated or triggered abilities, by face and place among those of its kind: the
/// same site on every build of the card.</summary>
internal readonly record struct ActivationSite(int Face, int Ordinal, ZoneType Zone = ZoneType.Battlefield,
    bool Triggered = false, bool Typed = false, (int Min, int Max)? LevelBand = null);

/// <summary>An activated or triggered line with no typed operation to compare, on the card as a deck builds it.</summary>
internal sealed record ReplayLine(int Number, string Text, int Face, FaceParagraph Paragraph, IReadOnlyList<string> Proofs,
    bool Triggered = false, bool UntypedOnly = false, LineEvents? Events = null, (int Min, int Max)? LevelBand = null);

/// <summary>What one game did with one site.</summary>
internal sealed class SiteUse
{
    internal int CostsPaid { get; set; }
    internal int TargetsChosen { get; set; }
    internal bool Resolved { get; set; }

    /// <summary>The events a triggered ability's resolved firings answered.</summary>
    internal HashSet<LineEvent> Events { get; } = [];
}

/// <summary>Watches the games of one replayed case. <paramref name="suppressed"/> resolves doing nothing, or only
/// its firings for <paramref name="only"/>; <paramref name="installed"/> stands in for a build that installed
/// other effects at a site.</summary>
internal sealed class ActivationWatch(
    (string Card, ActivationSite Site)? suppressed = null,
    Func<string, ActivationSite, List<IEffect>?>? installed = null,
    LineEvent? only = null) : IActivationProbe
{
    private readonly Dictionary<(string Card, ActivationSite Site), SiteUse> _uses = new();

    internal IReadOnlyDictionary<(string Card, ActivationSite Site), SiteUse> Uses => _uses;

    /// <summary>The suppressed operation reached its resolution, so what failed after it failed for it.</summary>
    internal bool Suppressed { get; private set; }

    // A stack copy keeps ActivatedFromId (CR 707.10), but was never activated. Only
    // the exact object reported after payment can establish or lose an outcome.
    private readonly Dictionary<ActivatedAbility, (string Card, ActivationSite Site)> _paid =
        new(ReferenceEqualityComparer.Instance);

    internal void Attach(Majik.Core.Game.Game game)
    {
        game.ProofObservers = new(Activation: this);
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (e.Ability is ActivatedAbility ability) Activated(ability);
        });
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility firing)
                lock (_uses) _answered[firing] = LineEvents.Answered(e.TriggeringEvent, firing.Source);
        });
    }

    // What each queued firing answered. A registration reused after it resolved is queued again, and named again.
    private readonly Dictionary<TriggeredAbility, IReadOnlyList<LineEvent>> _answered =
        new(ReferenceEqualityComparer.Instance);

    private IReadOnlyList<LineEvent> Answered(TriggeredAbility firing) =>
        _answered.TryGetValue(firing, out var events) ? events : [];

    private bool Silenced((string Card, ActivationSite Site) key, TriggeredAbility firing) =>
        key == suppressed && (only is not { } e || Answered(firing).Contains(e));

    private void Activated(ActivatedAbility onStack)
    {
        if (Find(onStack) is not { } key) return;
        lock (_uses)
        {
            _paid.Add(onStack, key);
            var use = Use(key);
            use.CostsPaid += onStack.Costs.Count;
            use.TargetsChosen += onStack.ChosenTargets.Sum(slot => slot.Count);
        }
    }

    public List<IEffect>? Resolving(ActivatedAbility onStack)
    {
        lock (_uses)
        {
            if (!_paid.TryGetValue(onStack, out var key)) return null;
            return key == suppressed ? [] : installed?.Invoke(key.Card, key.Site);
        }
    }

    public void Resolved(ActivatedAbility onStack)
    {
        lock (_uses)
        {
            if (!_paid.Remove(onStack, out var key)) return;
            if (key == suppressed) Suppressed = true;
            else Use(key).Resolved = true;
        }
    }

    private SiteUse Use((string, ActivationSite) key)
    {
        if (!_uses.TryGetValue(key, out var use)) _uses.Add(key, use = new SiteUse());
        return use;
    }

    public List<IEffect>? Resolving(TriggeredAbility firing)
    {
        lock (_uses)
        {
            if (Find(firing) is not { } key) return null;
            return Silenced(key, firing) ? [] : installed?.Invoke(key.Card, key.Site);
        }
    }

    public void Resolved(TriggeredAbility firing)
    {
        lock (_uses)
        {
            if (Find(firing) is not { } key) return;
            if (Silenced(key, firing)) Suppressed = true;
            else
            {
                Use(key).Resolved = true;
                Use(key).Events.UnionWith(Answered(firing));
            }
        }
    }

    // A firing names the ability registered on the card (CR 603.3). A copy's or a granted ability is at no site.
    private (string Card, ActivationSite Site)? Find(TriggeredAbility firing) =>
        firing.Source is Card card && _built.TryGetValue(card, out var sites)
        && sites.TryGetValue(firing.RegisteredOriginal.Id, out var site) ? (SplitCards.PrintedName(card), site) : null;

    // The object on the stack names the ability that was activated (CR 602.2a), including a child of its own
    // printed level symbol (CR 711.2b). An ability acquired from another object or by copying is at no site.
    private readonly ConditionalWeakTable<Card, Dictionary<Guid, ActivationSite>> _built = new();

    internal void BuiltForGame(ICard source)
    {
        if (source is not Card card) return;
        var sites = ActivationReplay.Sites(card).ToDictionary(s => s.Id, s => s.Site);
        if (sites.Count != 0) _built.Add(card, sites);
    }

    private (string, ActivationSite)? Find(ActivatedAbility onStack)
    {
        if (onStack.ActivatedFromId is not { } id || onStack.Source is not Card card
            || !_built.TryGetValue(card, out var sites) || !sites.TryGetValue(id, out var site)) return null;
        return (SplitCards.PrintedName(card), site);
    }
}

/// <summary>
/// #6317 — the evidence for an activation no record type describes: the line's own named games, played again on
/// fresh builds. A site is evidence for a line when a game that passes activates and resolves it, and the same
/// game fails an assertion once that site alone resolves doing nothing. A game that is skipped, cannot be run,
/// builds no watched game, fails on its own, crashes or times out is not evidence.
/// </summary>
internal sealed class ActivationReplay(
    Func<string, ActivationSite, List<IEffect>?>? installed = null,
    ILookup<(string Card, int Line), LineProofClaim>? claims = null)
{
    private static readonly Lazy<ILookup<(string Card, int Line), LineProofClaim>> Named = new(() =>
        DeckValidation.DeckValidation.Attributed().ToLookup(claim => claim.Item1, claim => claim.Claim));

    private readonly Dictionary<(MethodInfo, DataAttribute?), IReadOnlyList<object[]>> _cases = new();
    private readonly Dictionary<(MethodInfo, int, DataAttribute?), (Exception? Failure, ActivationWatch Watch)> _played = new();
    private readonly Dictionary<(MethodInfo, int, DataAttribute?, string, ActivationSite, LineEvent?), bool> _lost = new();

    /// <summary>Test cases run, the positive ones and those with a site suppressed.</summary>
    internal int Runs { get; private set; }

    /// <summary>The card's own activated and triggered abilities, with the printed paragraph their build
    /// registered.</summary>
    internal static IEnumerable<(ActivationSite Site, Guid Id, IAbility Ability, FaceParagraph? Paragraph)> Sites(Card card)
    {
        var next = new int[2];
        foreach (var (registration, ability, grant) in ConstructedLines.Own(card, card.AbilitiesOfEveryFace,
                     includeLevelBands: true))
        {
            var face = card.OnPrintedFace(registration, 1, out var paragraph) ? 1 : 0;
            if (face == 0) card.OnPrintedFace(registration, 0, out paragraph);
            var site = new ActivationSite(face, next[face]++, ActivationZone.Of(ability), LevelBand: ConstructedLines.LevelBandOf(grant));
            yield return (site, ability.Id, ability, paragraph);
        }
        next = new int[2];
        foreach (var ability in ConstructedTriggers.Own(card))
        {
            var face = ConstructedTriggers.FaceOfAbility(card, ability);
            yield return (new ActivationSite(face, next[face]++, Triggered: true, Typed: ability.Program is not null),
                ability.Id, ability, null);
        }
    }

    /// <summary>Gives each line its own site. <paramref name="sites"/> are those of the card a deck builds,
    /// with their paragraphs; <paramref name="taken"/> already stand for a typed operation.</summary>
    internal (IReadOnlyDictionary<int, ActivationSite> Matched, IReadOnlyList<string> Problems) Match(
        string card, IReadOnlyList<ReplayLine> lines, IReadOnlyDictionary<ActivationSite, FaceParagraph?> sites,
        IReadOnlySet<ActivationSite> taken, IReadOnlySet<int>? uncheckedFaces = null)
    {
        var candidates = new Dictionary<ReplayLine, HashSet<ActivationSite>>();
        var shown = new Dictionary<ReplayLine, Dictionary<ActivationSite, HashSet<LineEvent>>>();
        var notes = new Dictionary<ReplayLine, SortedSet<string>>();
        foreach (var line in lines)
        {
            // CR 113.6: a hand ability (e.g. cycling) cannot prove a battlefield activation.
            var zone = PrintedZoneAbilities.LinesOf(line.Paragraph.Text).SingleOrDefault()?.Zone ?? ZoneType.Battlefield;
            var open = sites.Where(site => site.Key.Triggered == line.Triggered
                && site.Key.Face == line.Face && site.Key.Zone == zone && site.Key.LevelBand == line.LevelBand && !taken.Contains(site.Key)
                // A line with a typed operation is not proved by another one's (#6318).
                && !(line.UntypedOnly && site.Key.Typed)
                && (site.Value is { } paragraph ? paragraph == line.Paragraph
                    : line.Triggered || uncheckedFaces?.Contains(line.Face) != true))
                .Select(site => site.Key).ToHashSet();
            notes[line] = new SortedSet<string>(StringComparer.Ordinal);
            if (open.Count == 0 && !line.Triggered && uncheckedFaces?.Contains(line.Face) == true)
                notes[line].Add("an unchecked activation on this face requires a registration for this paragraph");
            shown[line] = Evidence(card, line, open, notes[line]);
            candidates[line] = shown[line].Keys.ToHashSet();
        }

        // No permutation search: a line with one site left takes it, and that may settle another.
        var matched = new Dictionary<int, ActivationSite>();
        var used = new HashSet<ActivationSite>();
        for (var settled = -1; settled != matched.Count;)
        {
            settled = matched.Count;
            while (candidates.FirstOrDefault(entry => !matched.ContainsKey(entry.Key.Number) && !Several(entry.Key)
                       && entry.Value.Except(used).Count() == 1) is { Key: { } line })
            {
                var site = candidates[line].Except(used).Single();
                matched.Add(line.Number, site);
                used.Add(site);
            }

            // A line naming several events (CR 603.2) takes every registration its games depend on, one for all of
            // them or one for each, when they cover each event and no other line could be one of them.
            foreach (var line in lines.Where(line => Several(line) && !matched.ContainsKey(line.Number)))
            {
                var left = candidates[line].Except(used).ToArray();
                var events = line.Events!;
                if (left.Length == 0 || left.Length > events.Alternatives.Count + events.Later.Count
                    || Unshown(line, left).Any() || lines.Any(other => other != line
                        && !matched.ContainsKey(other.Number) && candidates[other].Overlaps(left))) continue;
                matched.Add(line.Number, left[0]);
                used.UnionWith(left);
            }
        }

        var problems = lines.Where(line => !matched.ContainsKey(line.Number)).Select(line =>
        {
            var left = candidates[line].Except(used).Count();
            var unshown = Several(line) && left > 0 ? Unshown(line, candidates[line].Except(used).ToArray()).ToArray() : [];
            var why = unshown.Length > 0 ? "no game depends on an installed ability for " +
                    string.Join(" or ", unshown.Select(e => $"{(e.Self ? "its own " : "")}{e.Verb}"))
                : left > 1 ? $"its games cannot tell {left} installed abilities apart"
                : candidates[line].Count > 0 ? "the only ability its games depend on belongs to another line"
                : sites.Keys.All(site => site.Triggered != line.Triggered)
                    ? $"the built card has no {(line.Triggered ? "triggered" : "activated")} ability of its own"
                : "no game depends on an installed ability" +
                    (notes[line].Count == 0 ? "" : " (" + string.Join("; ", notes[line]) + ")");
            return $"{card} line {line.Number} [{line.Text}] named game: {why}. Cited: {string.Join(", ", line.Proofs)}";
        }).ToArray();
        return (matched, problems);

        static bool Several(ReplayLine line) => line.Events is { NamesSeveral: true };

        IEnumerable<LineEvent> Unshown(ReplayLine line, IReadOnlyList<ActivationSite> over) =>
            line.Events!.Alternatives.Where(e => !over.Any(site => shown[line][site].Contains(e)));
    }

    // A family's per-card theories: each case that names the card is one of its games.
    private static readonly Lazy<ILookup<string, LineProofClaim>> Families = new(() => (
        from type in FamilyLines.Sources
        from family in FamilyLines.DeclaredFamilies(type)
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        where method.IsDefined(typeof(TheoryAttribute)) && method.GetParameters() is [var first, ..]
            && first.ParameterType == typeof(string)
        select (family, claim: new LineProofClaim($"{type.Name}.{method.Name}", [], Method: method, CardCases: true)))
        .ToLookup(entry => entry.family, entry => entry.claim, StringComparer.Ordinal));

    private static IEnumerable<LineProofClaim> FamilyCases(IReadOnlyList<string> proofs) =>
        proofs.Where(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal))
            // A family may cite under other names (the predefined tokens), and is played under its own.
            .SelectMany(p => ConstructedLines.CitationReaders[p[CardRecords.FamilyProofPrefix.Length..].Split('(')[0]])
            .Distinct().SelectMany(family => Families.Value[family.Name]);

    /// <summary>The sites a game depends on, and for a line naming several events those it depends on each for.</summary>
    private Dictionary<ActivationSite, HashSet<LineEvent>> Evidence(string card, ReplayLine line,
        HashSet<ActivationSite> open, ISet<string> notes)
    {
        var found = new Dictionary<ActivationSite, HashSet<LineEvent>>();
        var events = line.Events is { NamesSeveral: true } several
            ? several.Alternatives.Concat(several.Later).ToArray() : null;
        var cited = (claims ?? Named.Value)[(card, line.Number)].Where(claim => !claim.IsRestrictionCheck
            && line.Proofs.Contains(claim.Test)).Concat(FamilyCases(line.Proofs)).ToArray();
        if (cited.Length == 0) notes.Add("no runnable test is cited");
        // All eligible sites have witnesses, for every event where the line names several. Further cases cannot
        // change that, and xUnit still runs every cited case independently.
        bool Done() => found.Count == open.Count
            && (events is null || line.Events!.Alternatives.All(e => found.Values.Any(set => set.Contains(e))));
        foreach (var claim in cited)
        {
            if (Done()) break;
            if (claim.Method is not { } method || !DoneRecords.IsARealGameTest(claim.Test, out _))
            {
                notes.Add($"{claim.Test} is not a real game");
                continue;
            }
            IReadOnlyList<object[]> cases;
            try
            {
                if (!_cases.TryGetValue((method, claim.Case), out cases!))
                    _cases.Add((method, claim.Case), cases = ProofCases.Of(method, claim.Case, claim.Test));
            }
            catch (InvalidOperationException e)
            {
                notes.Add(e.Message);
                continue;
            }
            for (var i = 0; i < cases.Count && !Done(); i++)
            {
                if (claim.CardCases && !cases[i].Contains(card)) continue;
                if (!_played.TryGetValue((method, i, claim.Case), out var played))
                    _played.Add((method, i, claim.Case), played = Play(method, cases[i], claim.Test, new ActivationWatch(installed: installed)));
                var used = played.Watch.Uses.Where(use => use.Key.Card == card && use.Value.Resolved
                    && open.Contains(use.Key.Site)).ToArray();
                if (played.Failure is { } failure)
                {
                    notes.Add($"{claim.Test} fails: {failure.GetType().Name}");
                    continue;
                }
                if (used.Length == 0) notes.Add($"{claim.Test} resolves none of them");
                foreach (var use in used)
                {
                    var site = use.Key.Site;
                    foreach (var only in events is null ? [null] : events.Where(use.Value.Events.Contains).Cast<LineEvent?>())
                    {
                        if (found.TryGetValue(site, out var proved) && (only is not { } e || proved.Contains(e))) continue;
                        var key = (method, i, claim.Case, card, site, only);
                        if (!_lost.TryGetValue(key, out var lost))
                        {
                            var (without, watch) = Play(method, cases[i], claim.Test,
                                new ActivationWatch((card, site), installed, only));
                            _lost.Add(key, lost = watch.Suppressed && without is XunitException);
                        }
                        if (!lost) notes.Add($"{claim.Test} does not fail an assertion without it");
                        else
                        {
                            if (proved is null) found.Add(site, proved = []);
                            if (only is { } shownFor) proved.Add(shownFor);
                        }
                    }
                }
            }
        }
        return found;
    }

    private (Exception? Failure, ActivationWatch Watch) Play(MethodInfo method, object[] arguments, string test, ActivationWatch watch)
    {
        Runs++;
        return (ProofCases.Run(method, arguments, watch.Attach, test, watch.BuiltForGame), watch);
    }
}
