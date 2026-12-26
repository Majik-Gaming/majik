using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Api;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5000 — the family of the printed line that is wholly "Flash" on a
/// permanent card (CR 702.8a: "You may cast this card any time you could
/// cast an instant."). Flash is a permission to cast, so every card with a
/// definition that prints the line is cast in real games at the two times a
/// card of its types could not be (CR 307.1 by way of 302.1, 303.1, 304.1):
/// in an opponent's upkeep, and on its controller's turn with a spell on the
/// stack. Each time the game offers the cast, and a creature card without
/// flash in the same hand, with the mana for it in the same pool, is not
/// offered (it is, in its controller's main phase with the stack empty);
/// the cast is then made, its cost is paid and the spell is on the stack.
/// Flash changes when, not what it costs: one mana short, it is refused
/// there too. What the permanent does as it enters is its other lines'
/// proof. The mechanism is proved once (<c>KeywordEnforcement.Timing</c>,
/// Orcish Bowmasters); the citation is <c>family:flash(this)</c>.
/// <para>The card without flash is read from the offer
/// (<see cref="PriorityLegalActions"/>), the actions a client shows and the
/// bot chooses among; the engine's cast path does not check timing a second
/// time (#3595), and this family does not claim it does.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(FlashFamily))]
[PlaysFamily("flash")]
public sealed class FlashLinesInAGameTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new FlashLinesInAGameTests(new NoOutput()).EveryFlashLine_LetsItsCardBeCastWhenAnInstantCouldBe(name));

    private const string FamilyId = "line.flash";

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("flash");

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryFlashLine_LetsItsCardBeCastWhenAnInstantCouldBe(string name)
    {
        Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once");
        await FlashGame.Plays(name, Variant.Plain);
    }

    // ── The scenarios of line-shape proof design 4.6 ────────────────────

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task BaselineAndMutations_ExerciseEveryPrintedReading()
    {
        var proof = ProofRunner.For(new FlashProof());
        proof.PoolReadings.Should().ContainSingle();
        foreach (var reading in proof.PoolReadings)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue("a card without the line is not offered at instant timing");
            var mutants = proof.Mutations(reading);
            foreach (var mutant in mutants)
                (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
            output.WriteLine($"Baseline: {mutants.Count} reading mutants and the omitted line killed");
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 108.3, 109.5, 601.2a — the caster is not the owner of the card, cast from the owner's exile.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryClaimedCard() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 707.10 — a copy of the spell is made by the other player and is not cast.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryClaimedCard() => Sweep(Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    // CR 101.4, 102.3 — the caster sits third, and the active player is a seat that is not its own.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryClaimedCard() => Sweep(Variant.ThreeSeats);

    private async Task Sweep(Variant variant)
    {
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(60),
            () => new FlashProof().Sweep("", variant, (card, cell) => FlashGame.Plays(card, cell), output,
                (card, cell) => FlashGame.Plays(card, cell, omitLine: true)),
            elapsed => output.WriteLine($"{variant}: {elapsed.TotalMilliseconds:F0} ms, {GC.GetTotalAllocatedBytes(precise: true) - allocated:N0} allocated bytes"));
    }

    // ── The rule it cites, and the marker the timing reads ──────────────

    [Fact]
    public void TheFamilyCitesFlashsOwnRule_AndNotFear()
    {
        var info = FamilyRegistry.LineFamily("flash").Info;
        info.Rules.Should().Contain("CR 702.8a").And.NotContain(rule => rule.Contains("702.36", StringComparison.Ordinal));
        // The families report shows the rules the reader declares (#6172).
        var columns = FamilyColumns.Of(FamilyRegistry.LineFamilies, FamilyLines.Sources)("flash");
        columns.Rules.Should().Contain("CR 702.8a").And.NotContain("702.36");
    }

    // The cards this family's definition unlocked (#6097): each is playable, with every printed line proved, at two and
    // three seats, and its permission is the marker once.
    [Theory]
    [InlineData("Captain America's Motorcycle")]
    [InlineData("Fire Nation Ambushers")]
    [InlineData("Kolinahr Priest")]
    [InlineData("Raging Kavu")]
    [InlineData("Saru, Unthreatened")]
    public void ADefinitionBuiltCard_HasTheMarkerOnce_AndIsPlayableAtTwoAndThreeSeats(string name)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        card.Abilities.OfType<KeywordAbility>().Count(k => k.Keyword == "Flash").Should().Be(1);
        TimingRules.CanCastAtInstantSpeed(card).Should().BeTrue();
        CardImplementation.IsPlayable(name, out var reason).Should().BeTrue(reason);
        Family.LinesOf(name).Should().ContainSingle().Which.Line.Should().Be(1);
        CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
        foreach (var seats in new[] { 2, 3 })
            CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty($"{name} is playable at {seats} seats");
    }

    // Offering 100 flash cards reads each card's marker once: the allocation the offer makes grows with the cards in hand.
    [Fact]
    public void TheOffer_ScalesLinearly_WithTheFlashCardsInHand()
    {
        long Bytes(int cards)
        {
            using var game = new TestGame();
            game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
            var held = Enumerable.Range(0, cards).Select(_ => game.Place(game.Alice, "Fire Nation Ambushers", ZoneType.Hand)).ToList();
            game.AddMana(game.Alice, "2B");
            KeywordLines.Offer(game, game.Alice);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var offered = KeywordLines.Offer(game, game.Alice).CastableCardIds;
            var spent = GC.GetAllocatedBytesForCurrentThread() - before;
            held.Should().OnlyContain(card => offered.Contains(card.InstanceId));
            return spent;
        }

        var (half, full) = (Bytes(50), Bytes(100));
        output.WriteLine($"offer allocation: 50 cards {half} bytes, 100 cards {full} bytes");
        full.Should().BeLessThanOrEqualTo(half * 5 / 2, "doubling the cards doubles the work, no more");
    }

    // CR 702.8a, 604.1 — a card that has lost its marker is no longer offered at instant timing.
    [Fact]
    public async Task ACardThatLostItsPermission_IsNotOfferedAtInstantTiming()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        var card = game.Place(game.Alice, "Kolinahr Priest", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().Contain(card.InstanceId);
        card.RemoveAbility(card.Abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Flash"));
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().NotContain(card.InstanceId);
        await Task.CompletedTask;
    }
}
