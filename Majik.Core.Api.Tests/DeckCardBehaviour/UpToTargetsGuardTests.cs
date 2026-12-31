using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4349 — the class guard for "up to N target" (CR 115.1b, 601.2c, 602.2b):
/// over every implemented card, built through the deck path, every target
/// requirement of its spell, activated, loyalty and triggered abilities that
/// reads "up to …" or "any number of …" takes zero targets, and the targets
/// prompt the engine raises for it says so (<see cref="Dtos.TargetsViewDto.MinTargets"/>
/// = 0). And every implemented card whose printed text says "up to N target"
/// has at least as many such requirements as printed phrases, the widest of
/// them taking the largest printed N. That last count is what keeps "up to two
/// other targets" one requirement, which refuses the same target twice
/// (CR 115.3): two requirements of one target each would not. A typed reflexive frame declares
/// its own targets, which are chosen when it is put on the stack (CR 603.12, 603.3d).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class UpToTargetsGuardTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static readonly Regex UpToWording = new(@"\b(?:up\s+to|any\s+number\s+of)\b", RegexOptions.IgnoreCase);

    /// <summary>"up to one target", "up to two other target", "up to X target", "any number of target".</summary>
    private static readonly Regex PrintedUpTo = new(
        @"\b(?:up\s+to\s+(?<n>one|two|three|four|five|six|seven|eight|nine|ten|x|\d+)|any\s+number\s+of)\s+(?:other\s+)?target",
        RegexOptions.IgnoreCase);

    private static readonly string[] NumberWords =
        ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>The N a <see cref="PrintedUpTo"/> phrase prints; 0 for "X" and
    /// "any number of", which print none.</summary>
    private static int PrintedNumber(Match phrase)
    {
        var n = phrase.Groups["n"].Value;
        return int.TryParse(n, out var digits)
            ? digits
            : Array.IndexOf(NumberWords, n.ToLowerInvariant()) + 1;
    }

    private static MatchCollection OptionalPhrases(string? oracle) =>
        PrintedUpTo.Matches(PrintedTargetPhrase.RulesWithKeywordTargets(oracle));

    [Theory]
    [InlineData("Support 2", 2)]
    [InlineData("When this creature enters, support 6.", 6)]
    [InlineData("Tap up to two target creatures.", 2)]
    [InlineData("Soulshift 4, soulshift 4 (You may return up to one target Spirit card.)", 0)]
    public void OptionalPhrasesUseRulesAndKeywordRequirements(string text, int maximum)
    {
        var phrases = OptionalPhrases(text);
        if (maximum == 0)
            phrases.Should().BeEmpty();
        else
            PrintedNumber(phrases.Should().ContainSingle().Subject).Should().Be(maximum);
    }

    /// <summary>Cards that print "up to N target" but are known not to carry an
    /// optional requirement yet, each with its open issue. Shrink-only.</summary>
    private static readonly IReadOnlyDictionary<string, string> KnownGaps =
        ExceptionList.Rows("Majik.Core.Api.Tests/DeckCardBehaviour/up-to-targets-gaps.tsv", columns: 3)
            .ToDictionary(r => r[0], r => r[1], StringComparer.Ordinal);

    /// <summary>"Any number of targets" that must still be at least one, with
    /// the rule. Not gaps.</summary>
    private static readonly Dictionary<string, string> AtLeastOne = new(StringComparer.Ordinal)
    {
        // Damage divided among the targets: each gets at least 1, so there is at
        // least one target (CR 601.2d).
        ["Avacyn's Judgment"] = "CR 601.2d",
    };

    /// <summary>One target requirement of a built card. <paramref name="Modal"/>:
    /// it belongs to a modal spell's mode, whose request carries 0 until the
    /// mode is chosen and then demands <see cref="TargetRequest.AsChosenMode"/>'s
    /// minimum (SpellCastFlow).</summary>
    private sealed record Found(string Card, TargetRequest Request, bool Modal = false)
    {
        /// <summary>The fewest targets the requirement takes when it is asked.</summary>
        public TargetRequest Asked => Modal ? Request.AsChosenMode() : Request;
    }

    private static readonly Lazy<(IReadOnlyDictionary<string, ICard> Cards, Player Alice, Player Bob)> Live = new(() =>
    {
        var shells = new List<ICard>();
        foreach (var name in ImplementedCardNames.All.OrderBy(n => n, StringComparer.Ordinal))
        {
            var e = Repo.GetByName(name);
            if (e != null) shells.Add(DeckCardShellBuilder.Build(e));
        }
        var facade = GameFacade.Create("up-to-guard-A", "up-to-guard-B", shells, Array.Empty<ICard>(), cardRepo: Repo);
        var byName = new Dictionary<string, ICard>(StringComparer.Ordinal);
        foreach (var c in facade.Alice.Zones.GetZone(ZoneType.Library).GetCards()) byName.TryAdd(c.Name, c);
        return (byName, facade.Alice, facade.Bob);
    });

    private static IEnumerable<(TargetRequest Request, bool Modal)> RequestsOf(ICard card, Player caster,
        Func<ICard, Player, Majik.Core.Stack.Stack?, Majik.Core.Game.SpellDefinition?>? spells)
    {
        foreach (var a in PrintedAbilities.IncludingStationSymbols(card))
        {
            IReadOnlyList<TargetRequest> reqs = a switch
            {
                ActivatedAbility x => x.TargetRequests,
                LoyaltyAbility l => l.TargetRequests,
                TriggeredAbility tr => tr.TargetRequests,
                _ => Array.Empty<TargetRequest>(),
            };
            foreach (var r in reqs) yield return (r, false);
            var effect = a switch
            {
                ActivatedAbility { Definition: ActivatedAbilityDef frame } => frame.Effect,
                TriggeredAbility { Definition: { } frame } => frame.Effect,
                _ => null,
            };
            foreach (var frame in DefinitionReflexiveFrames.In(effect))
                foreach (var target in frame.Targets)
                    yield return (TargetRequest.For(target, frame.Effect), false);
        }
        // A quoted ability from a layer grant lives on its recipient (CR 613.1f).
        // The granting card's printed requirement is carried by the grant's definition.
        if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition)
        {
            var grants = definition.Faces.SelectMany(face => face.Abilities).OfType<AbilityDef.Static>()
                .SelectMany(frame => frame.Effect.Parts).OfType<LayerPart.Abilities>()
                .Select(part => part.Change).OfType<AbilityChange.AddAbilities>().SelectMany(change => change.Added);
            foreach (var grant in grants)
            {
                var (targets, effect) = grant switch
                {
                    ActivatedAbilityDef activation => (activation.Targets, activation.Effect),
                    TriggeredAbilityDef trigger => (trigger.Targets, trigger.Effect),
                    _ => default,
                };
                if (effect is null) continue;
                foreach (var target in targets) yield return (TargetRequest.For(target, effect), false);
                foreach (var frame in DefinitionReflexiveFrames.In(effect))
                    foreach (var target in frame.Targets)
                        yield return (TargetRequest.For(target, frame.Effect), false);
            }
        }
        if (card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery))
        {
            Majik.Core.Game.SpellDefinition? def = null;
            try { def = spells?.Invoke(card, caster, null); } catch { /* not bound here: seen by the cast tests */ }
            if (def is null) yield break;
            Interlocked.Increment(ref _spellsBound);
            // A kicked cast can replace the targets of the ordinary spell (CR 702.33g).
            foreach (var form in new[] { def, def.Kicked }.OfType<SpellDefinition>())
            {
                foreach (var request in form.TargetRequests) yield return (request, form.Modes.Count > 0);
                foreach (var frame in DefinitionReflexiveFrames.In(form.Effect))
                    foreach (var target in frame.Targets)
                        yield return (TargetRequest.For(target, frame.Effect), false);
            }
        }
    }

    private static int _spellsBound;

    private List<Found> AllRequests()
    {
        var (cards, alice, _) = Live.Value;
        var spells = SpellDefinitionResolverFactory.Create(Repo);
        _spellsBound = 0;
        var all = cards.Values.SelectMany(c => RequestsOf(c, alice, spells).Select(r => new Found(c.Name, r.Request, r.Modal))).ToList();
        output.WriteLine($"cards {cards.Count}, instants and sorceries bound {_spellsBound} of " +
            $"{cards.Values.Count(c => c.HasType(CardType.Instant) || c.HasType(CardType.Sorcery))}, target requirements {all.Count}");
        return all;
    }

    [Fact]
    public void EveryUpToRequirement_TakesZeroTargets_AndItsPromptSaysMinimumZero()
    {
        var (_, alice, bob) = Live.Value;
        var upTo = AllRequests().Where(f => UpToWording.IsMatch(f.Request.Description ?? "")).ToList();
        output.WriteLine($"CLASS up-to target requirements {upTo.Count} on {upTo.Select(f => f.Card).Distinct().Count()} cards");
        upTo.Count.Should().BeGreaterThan(20, "the scan must reach the class");

        // A modal mode's request is checked as it is asked once its mode is
        // chosen (Found.Asked): a PrintedMinTargets of 1 on an "up to" mode is
        // the same defect.
        var wrongMin = upTo.Where(f => f.Asked.MinTargets != 0 && !AtLeastOne.ContainsKey(f.Card))
            .Select(f => $"{f.Card}: '{f.Request.Description}' min {f.Asked.MinTargets}" +
                (f.Modal ? " when its mode is chosen" : "")).ToList();
        wrongMin.Should().BeEmpty("CR 115.1b — \"up to N\" and \"any number of\" targets allow zero");

        var badPrompt = new List<string>();
        foreach (var f in upTo)
        {
            var agent = new RemoteAgent(alice, _ => null, _ => null);
            var ctx = new Majik.Core.Game.GameContext(alice, new[] { alice, bob }, alice, 1,
                Majik.Core.StateMachine.StepStateType.PreCombatMain,
                alice.Game!.Services.Stack);
            // The prompt the engine raises offers the filtered live pool
            // (TargetRequest.WithCandidates); the count is the requirement's own.
            var req = f.Asked.WithCandidates(new object[] { bob });
            Majik.Core.Api.Dtos.TargetsViewDto? view = null;
            try
            {
                _ = agent.ChooseTargetsAsync(ctx, req);
                view = agent.PendingPayload?.TargetsView;
                agent.Submit(new ChooseTargetsCommand(Array.Empty<Guid>()) { PlayerId = alice.Id });
            }
            catch (Exception ex)
            {
                badPrompt.Add($"{f.Card}: '{f.Request.Description}' prompt or empty answer failed: {ex.Message}");
                continue;
            }
            var min = AtLeastOne.ContainsKey(f.Card) ? req.MinTargets : 0;
            if (view is null || view.MinTargets != min || view.MaxTargets != f.Request.MaxTargets)
                badPrompt.Add($"{f.Card}: '{f.Request.Description}' prompt says {view?.MinTargets}..{view?.MaxTargets}");
        }
        badPrompt.Should().BeEmpty("the targets prompt says the requirement may take zero targets, and accepts none");
    }

    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_UP_TO_TARGET_GAPS")]
    public void EveryImplementedCardPrintingUpToNTarget_HasTheOptionalRequirementsItPrints()
    {
        var byCard = AllRequests().GroupBy(f => f.Card).ToDictionary(g => g.Key, g => g.Select(f => f.Asked).ToList());
        var printed = Live.Value.Cards.Keys
            .Order(StringComparer.Ordinal)
            .Select(name => (Name: name, Phrases: OptionalPhrases(Repo.GetByName(name)?.OracleText)))
            .Where(card => card.Phrases.Count > 0)
            .ToDictionary(card => card.Name, card => card.Phrases, StringComparer.Ordinal);
        output.WriteLine($"CLASS implemented cards printing \"up to N target\": {printed.Count}");
        printed.Count.Should().BeGreaterThan(20, "the scan must reach the class");

        bool Optional(string n)
        {
            var phrases = printed[n];
            var optional = byCard.GetValueOrDefault(n)?.Where(r => r.MinTargets == 0 && r.MaxTargets > 0).ToList();
            return optional is { Count: > 0 }
                && optional.Count >= phrases.Count
                && optional.Max(r => r.MaxTargets) >= phrases.Max(PrintedNumber);
        }
        var missing = printed.Keys
            .Where(n => !KnownGaps.ContainsKey(n) && !AtLeastOne.ContainsKey(n) && !Optional(n))
            .ToList();
        foreach (var n in missing)
            output.WriteLine($"MISSING {n}: " + string.Join("; ", byCard.GetValueOrDefault(n)?.Select(r => $"'{r.Description}' {r.MinTargets}..{r.MaxTargets}") ?? ["no requirement on the built card"]));
        missing.Should().BeEmpty("a card printing \"up to N target\" carries, for each phrase, a requirement " +
            "that takes zero targets, and one that takes N different ones");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_UP_TO_TARGET_GAPS") == "1")
            Ratchet.Prune("Majik.Core.Api.Tests/DeckCardBehaviour/up-to-targets-gaps.tsv",
                row => !printed.ContainsKey(row[0]) || Optional(row[0]));
    }
}
