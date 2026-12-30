using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>
/// Unit tests for <see cref="EscapeAltCostProbe"/> — surfaces
/// <see cref="EscapeAlternativeCost"/> candidates for the heuristic
/// bot's CR 702.138 enumeration. Validates zone filtering + the
/// "exile N OTHER graveyard cards" pre-filter.
/// </summary>
public class EscapeAltCostProbeTests
{
    private const string Phlage = "Phlage, Titan of Fire's Fury";

    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private Majik.Core.Stack.Stack _stack => _game.Services.Stack;

    [Fact]
    public void CandidatesFor_InGraveyard_SufficientOthers_EmitsCandidate()
    {
        var phlage = _game.Place(_alice, Phlage, ZoneType.Graveyard);
        // Phlage's Escape rider is 5 OTHER cards.
        for (int i = 0; i < 5; i++) InGrave(_alice, new Instant($"F{i}", "{1}"));

        var probe = new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup);
        var candidates = probe.CandidatesFor(phlage, _alice, Ctx()).ToList();

        candidates.Should().HaveCount(1);
        candidates[0].Should().BeOfType<EscapeAlternativeCost>()
            .Which.ExileFromGraveyardCount.Should().Be(5);
    }

    [Fact]
    public void CandidatesFor_InHand_NoCandidates()
    {
        // Phlage in hand, not graveyard — Escape not legal (CR 702.138a).
        var phlage = _game.Place(_alice, Phlage, ZoneType.Hand);

        var probe = new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup);
        probe.CandidatesFor(phlage, _alice, Ctx()).Should().BeEmpty();
    }

    [Fact]
    public void CandidatesFor_InsufficientOthers_NoCandidates()
    {
        // Phlage + only 2 others → pre-filter skips, needs 5 others.
        var phlage = _game.Place(_alice, Phlage, ZoneType.Graveyard);
        InGrave(_alice, new Instant("F1", "{1}"));
        InGrave(_alice, new Instant("F2", "{1}"));

        var probe = new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup);
        probe.CandidatesFor(phlage, _alice, Ctx()).Should().BeEmpty();
    }

    [Fact]
    public void CandidatesFor_OpponentGraveyard_NoCandidates()
    {
        var phlage = _game.Place(_bob, Phlage, ZoneType.Graveyard);
        for (int i = 0; i < 5; i++) InGrave(_bob, new Instant($"F{i}", "{1}"));

        var probe = new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup);
        // Caster is Alice — card lives in Bob's graveyard.
        probe.CandidatesFor(phlage, _alice, Ctx()).Should().BeEmpty();
    }

    [Fact]
    public void CandidatesFor_NonEscapeCard_NoCandidates()
    {
        var random = InGrave(_alice, new Instant("Random Card", "{R}"));
        // Stock graveyard with extras so absence of candidates is about the
        // lookup, not the other-card pool.
        InGrave(_alice, new Instant("F1", "{1}"));
        InGrave(_alice, new Instant("F2", "{1}"));
        InGrave(_alice, new Instant("F3", "{1}"));
        InGrave(_alice, new Instant("F4", "{1}"));
        InGrave(_alice, new Instant("F5", "{1}"));

        var probe = new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup);
        probe.CandidatesFor(random, _alice, Ctx()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Uro, Titan of Nature's Wrath", "{G}{G}{U}{U}", 5)]
    [InlineData(Phlage, "{R}{R}{W}{W}", 5)]
    [InlineData("Phoenix of Ash", "{2}{R}{R}", 3)]
    [InlineData("Kroxa, Titan of Death's Hunger", "{B}{B}{R}{R}", 5)]
    [InlineData("Cling to Dust", "{3}{B}", 5)]
    public void DefaultLookup_ReadsThePrintedPriceTheCardWasBuiltWith(string name, string cost, int others)
    {
        var card = _game.Place(_alice, name, ZoneType.Graveyard);

        var found = EscapeAltCostProbe.DefaultLookup(card)!.Value;

        found.EscapeManaCost.ToBraceString().Should().Be(cost);
        found.ExileCount.Should().Be(others);
    }

    [Fact]
    public void Registry_CreateDefault_IncludesEscapeProbe()
    {
        var registry = AlternativeCostProbeRegistry.CreateDefault();
        registry.Probes.OfType<EscapeAltCostProbe>().Should().HaveCount(1,
            "the default registry must ship with the Escape probe registered (CR 702.138)");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private T InGrave<T>(Player owner, T card) where T : Card
    {
        card.SetOwner(owner);
        _game.Place(owner, card, ZoneType.Graveyard);
        return card;
    }

    private GameContext Ctx() =>
        new(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);
}
