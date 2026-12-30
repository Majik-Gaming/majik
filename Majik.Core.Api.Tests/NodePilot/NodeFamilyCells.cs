using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

// The cells of the node families in the six scenarios (spec 4.7), each declared once by NodeFamilyCells (NodeFamilyCellsBase.cs): every
// cell plays every frame that holds one of the family's readings in the real activated frame (NodeCells); a scenario that cannot arise
// for a family is declared on its FamilyInfo with the rule, and the family derives from the base that has no cell for it.
// Generated games: the readings are the pool's, so a new reading of the family is played without a new test.
// A family whose cell differs from the base's overrides what the cell plays, and says why.

/// <summary>The unrestricted frame; the restricted one has cells of its own (<c>ActivatedRestrictionTests</c>).</summary>
[ProvesPartitions("unrestricted")]
public sealed class ActivatedFrameCells : NodeFamilyCellsWithReplacement<ActivatedFrameProof>;

/// <summary>Replacement: the life paid for a symbol is lost twice over, and the mana is spent as printed.</summary>
public sealed class ManaCostCells : NodeFamilyCellsWithReplacement<ManaCostProof>;

public sealed class TapCostCells : NodeFamilyCells<TapCostProof>;

public sealed class SacrificeSelfCostCells : NodeFamilyCellsWithReplacement<SacrificeSelfCostProof>;
public sealed class ExileSelfCostCells : NodeFamilyCellsWithReplacement<ExileSelfCostProof>;

public sealed class SacrificeCostCells : NodeFamilyCellsWithReplacement<SacrificeCostProof>;

public sealed class DiscardCostCells : NodeFamilyCellsWithReplacement<DiscardCostProof>;

public sealed class TapPermanentsCostCells : NodeFamilyCells<TapPermanentsCostProof>;

/// <summary>Replacement: a returned permanent is exiled instead, and the cost is paid all the same (CR 118.11, 614.6).</summary>
public sealed class ReturnPermanentsCostCells : NodeFamilyCellsWithReplacement<ReturnPermanentsCostProof>
{
    protected override async Task PlayReplacement()
    {
        foreach (var reading in Proof.PoolReadings)
        {
            using var game = new TestGame();
            var built = CardDefinition.Creature("Return fixture", "{1}", 2, 2).WithAbility(Proof.Wrap(reading)).Build();
            var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(built, game.Alice));
            var noun = reading.Noun[(reading.Noun.IndexOf(' ', StringComparison.Ordinal) + 1)..];
            var paid = Enumerable.Range(0, reading.Count).Select(i => TapNouns.Fodder(game, game.Alice, noun, i)).ToArray();
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.FromZone == ZoneType.Battlefield && intent.ToZone == ZoneType.Hand,
                (intent, _) => intent with { ToZone = ZoneType.Exile }));
            game.Script(game.Alice).QueueChoice(offered => [.. offered.OrderByDescending(paid.Contains).Take(reading.Count)]);

            (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()))
                .Should().BeTrue(reading.Object);

            paid.Should().OnlyContain(permanent => permanent.Zone == ZoneType.Exile, reading.Object);
            game.Services.Stack.IsEmpty.Should().BeFalse("the cost counts as paid");
        }
    }
}

public sealed class TargetPhraseCells : NodeFamilyCells<TargetPhraseProof>;

public sealed class AffectedThisCells : NodeFamilyCells<AffectedThisProof>;

/// <summary>Copy: a copy of an attachment uses its own host (CR 303.4f), played in every per-card game that reads the host.</summary>
public sealed class AffectedAttachedCells : NodeFamilyCells<AffectedAttachedProof>
{
    protected override async Task PlayCopy()
    {
        var failures = new List<string>();
        foreach (var game in PerCardGames.Games.Where(g => PilotReadings.Nodes(g.Tree).Any(n => n is Affected.AttachedHost)))
            if (await PerCardGames.Run(game, Variant.Copy, byName: false) is { } failure)
                failures.Add($"{game.Card} line {game.Number}: {failure}");
        Assert.Empty(failures);
    }
}

public sealed class AffectedTargetCells : NodeFamilyCells<AffectedTargetProof>;

public sealed class AffectedGroupCells : NodeFamilyCells<AffectedGroupProof>;

public sealed class PermanentNounCells : NodeFamilyCells<PermanentNounProof>;

public sealed class PumpEffectCells : NodeFamilyCells<PumpEffectProof>;

public sealed class GrantEffectCells : NodeFamilyCells<GrantEffectProof>;

public sealed class PumpAndGrantEffectCells : NodeFamilyCells<PumpAndGrantEffectProof>;

public sealed class SignedQuantityCells : NodeFamilyCells<SignedQuantityProof>;

public sealed class UntilEndOfTurnCells : NodeFamilyCells<UntilEndOfTurnProof>;

/// <summary>Replacement: the duration still ends on a real untap.</summary>
public sealed class ConditionalDurationCells : NodeFamilyCellsWithReplacement<ConditionalDurationProof>;

/// <summary>Replacement: CR 614.1a, 702.15b: what a given keyword causes is an event a replacement effect changes.</summary>
public sealed class GrantedKeywordCells : NodeFamilyCellsWithReplacement<GrantedKeywordProof>
{
    protected override async Task PlayReplacement()
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var bears = CombatKeywordLinesInAGameTests.Other(game, game.Alice, "Grizzly Bears");
        EffectDef.GrantKeywords.GrantTo(bears, "lifelink");
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [bears]);

        fought.DealtBy(bears, game.Bob).Should().Be(2);
        game.Alice.LifeTotal.Should().Be(24, "Boon Reflection doubles the 2 life the given lifelink gains");
    }
}

/// <summary>Stays as written: its one last-known-information cell plays the source leaving only (a linked object has no target to leave),
/// and its games, unlike the others', provoke no refused answer, so it is not given the allowance <see cref="NodeFamilyCells{TProof}"/> carries.</summary>
[Trait("NotAGuard", "plays the generated games of a family; the family guards check the family")]
public sealed class AffectedLinkedCells
{
    private const string F = "affected.linked";
    private static readonly AffectedLinkedProof Proof = new();

    [Fact]
    [ProvesFamily(F, Scenario.Baseline)]
    public Task Baseline() => NodeCells.Baseline(Proof);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange)]
    public Task ControlChange() => NodeCells.Under(Proof, Variant.ControlChange);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public Task SourceLeaves() => NodeCells.Under(Proof, Variant.SourceLeaves);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats)]
    public Task ThreeSeats() => NodeCells.Under(Proof, Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(F, Scenario.Copy)]
    public Task Copy() => NodeCells.Copied(Proof);
}
