using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>One of a card's own activated abilities, by face and place among them: the same site on every build
/// of the card.</summary>
internal readonly record struct ActivationSite(int Face, int Ordinal, ZoneType Zone = ZoneType.Battlefield);

/// <summary>An activated line that only named games prove, on the card as a deck builds it.</summary>
internal sealed record ReplayLine(int Number, string Text, int Face, FaceParagraph Paragraph, IReadOnlyList<string> Proofs);

/// <summary>What one game did with one site.</summary>
internal sealed class SiteUse
{
    internal int CostsPaid { get; set; }
    internal int TargetsChosen { get; set; }
    internal bool Resolved { get; set; }
}

/// <summary>Watches the games of one replayed case. <paramref name="suppressed"/> resolves doing nothing;
/// <paramref name="installed"/> stands in for a build that installed other effects at a site.</summary>
internal sealed class ActivationWatch(
    (string Card, ActivationSite Site)? suppressed = null,
    Func<string, ActivationSite, List<IEffect>?>? installed = null) : IActivationProbe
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
    }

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

    // The object on the stack names the ability that was activated (CR 602.2a). A granted or copied
    // ability is not one of the card's own and is at no site.
    private readonly ConditionalWeakTable<Card, Dictionary<Guid, ActivationSite>> _built = new();

    internal void BuiltForGame(ICard source)
    {
        if (source is not Card card) return;
        var sites = ActivationReplay.Sites(card).ToDictionary(s => s.Ability.Id, s => s.Site);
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
    private readonly Dictionary<(MethodInfo, int, DataAttribute?, string, ActivationSite), bool> _lost = new();

    /// <summary>Test cases run, the positive ones and those with a site suppressed.</summary>
    internal int Runs { get; private set; }

    /// <summary>The card's own activated abilities, with the printed paragraph their build registered.</summary>
    internal static IEnumerable<(ActivationSite Site, ActivatedAbility Ability, FaceParagraph? Paragraph)> Sites(Card card)
    {
        var next = new int[2];
        foreach (var (registration, ability, _) in ConstructedLines.Own(card, card.AbilitiesOfEveryFace))
        {
            var face = card.OnPrintedFace(registration, 1, out var paragraph) ? 1 : 0;
            if (face == 0) card.OnPrintedFace(registration, 0, out paragraph);
            yield return (new ActivationSite(face, next[face]++, ActivationZone.Of(ability)), ability, paragraph);
        }
    }

    /// <summary>Gives each line its own site. <paramref name="sites"/> are those of the card a deck builds,
    /// with their paragraphs; <paramref name="taken"/> already stand for a typed operation.</summary>
    internal (IReadOnlyDictionary<int, ActivationSite> Matched, IReadOnlyList<string> Problems) Match(
        string card, IReadOnlyList<ReplayLine> lines, IReadOnlyDictionary<ActivationSite, FaceParagraph?> sites,
        IReadOnlySet<ActivationSite> taken, IReadOnlySet<int>? uncheckedFaces = null)
    {
        var candidates = new Dictionary<ReplayLine, HashSet<ActivationSite>>();
        var notes = new Dictionary<ReplayLine, SortedSet<string>>();
        foreach (var line in lines)
        {
            // CR 113.6: a hand ability (e.g. cycling) cannot prove a battlefield activation.
            var zone = PrintedZoneAbilities.LinesOf(line.Paragraph.Text).SingleOrDefault()?.Zone ?? ZoneType.Battlefield;
            var open = sites.Where(site => site.Key.Face == line.Face && site.Key.Zone == zone && !taken.Contains(site.Key)
                && (site.Value is { } paragraph ? paragraph == line.Paragraph : uncheckedFaces?.Contains(line.Face) != true))
                .Select(site => site.Key).ToHashSet();
            notes[line] = new SortedSet<string>(StringComparer.Ordinal);
            if (open.Count == 0 && uncheckedFaces?.Contains(line.Face) == true)
                notes[line].Add("an unchecked activation on this face requires a registration for this paragraph");
            candidates[line] = Evidence(card, line, open, notes[line]);
        }

        // No permutation search: a line with one site left takes it, and that may settle another.
        var matched = new Dictionary<int, ActivationSite>();
        var used = new HashSet<ActivationSite>();
        while (candidates.FirstOrDefault(entry => !matched.ContainsKey(entry.Key.Number)
                   && entry.Value.Except(used).Count() == 1) is { Key: { } line })
        {
            var site = candidates[line].Except(used).Single();
            matched.Add(line.Number, site);
            used.Add(site);
        }

        var problems = lines.Where(line => !matched.ContainsKey(line.Number)).Select(line =>
        {
            var left = candidates[line].Except(used).Count();
            var why = left > 1 ? $"its games cannot tell {left} installed abilities apart"
                : candidates[line].Count > 0 ? "the only ability its games depend on belongs to another line"
                : sites.Count == 0 ? "the built card has no activated ability of its own"
                : "no game depends on an installed ability" +
                    (notes[line].Count == 0 ? "" : " (" + string.Join("; ", notes[line]) + ")");
            return $"{card} line {line.Number} [{line.Text}] named game: {why}. Cited: {string.Join(", ", line.Proofs)}";
        }).ToArray();
        return (matched, problems);
    }

    private HashSet<ActivationSite> Evidence(string card, ReplayLine line, HashSet<ActivationSite> open, ISet<string> notes)
    {
        var found = new HashSet<ActivationSite>();
        var cited = (claims ?? Named.Value)[(card, line.Number)].Where(claim => !claim.IsRestrictionCheck
            && line.Proofs.Contains(claim.Test)).ToArray();
        if (cited.Length == 0) notes.Add("no runnable test is cited");
        foreach (var claim in cited)
        {
            // All eligible sites have witnesses. Further cases cannot change this
            // candidate set, and xUnit still runs every cited case independently.
            if (found.Count == open.Count) break;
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
            for (var i = 0; i < cases.Count && found.Count < open.Count; i++)
            {
                if (!_played.TryGetValue((method, i, claim.Case), out var played))
                    _played.Add((method, i, claim.Case), played = Play(method, cases[i], claim.Test, new ActivationWatch(installed: installed)));
                var used = played.Watch.Uses.Where(use => use.Key.Card == card && use.Value.Resolved)
                    .Select(use => use.Key.Site).Where(open.Contains).Except(found).ToArray();
                if (played.Failure is { } failure)
                {
                    notes.Add($"{claim.Test} fails: {failure.GetType().Name}");
                    continue;
                }
                if (used.Length == 0) notes.Add($"{claim.Test} resolves none of them");
                foreach (var site in used)
                {
                    var key = (method, i, claim.Case, card, site);
                    if (!_lost.TryGetValue(key, out var lost))
                    {
                        var (without, watch) = Play(method, cases[i], claim.Test, new ActivationWatch((card, site), installed));
                        _lost.Add(key, lost = watch.Suppressed && without is XunitException);
                    }
                    if (lost) found.Add(site);
                    else notes.Add($"{claim.Test} does not fail an assertion without it");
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
