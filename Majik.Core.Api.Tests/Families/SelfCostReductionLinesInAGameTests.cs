using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games cast each claimed card from its caster's hand with permanents of the counted kind on the battlefield, one of
/// them the opponent's and one the count does not take: the card is refused with one mana less than the printed cost lowered
/// by the count, and cast with exactly that; with more counted than the generic part holds, its coloured mana is still paid
/// (CR 601.2f, 118.7c). The same games run with the counted permanents taken from their owner (CR 108.3, 109.5), at three
/// seats, with token copies (CR 707.2), and with a counted permanent (or an opponent, CR 800.4a) gone while the spell is on
/// the stack: what was paid stays paid and the next one costs more.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(SelfCostReductionFamily.FamilyName)]
public sealed class SelfCostReductionLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + SelfCostReductionFamily.FamilyName;
    private const string AffinityP = SelfCostReductionFamily.AffinityPartition;
    private const string UndauntedP = SelfCostReductionFamily.UndauntedPartition;
    private const string PerP = SelfCostReductionFamily.PerPermanentPartition;
    private const string TotalP = SelfCostReductionFamily.TotalPartition;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>A line of a level or a chapter acts only while its section does (CR 717, 711, 720, 715).</summary>
    public static bool Plays(CardEntity card, PrintedLine line) => line.Section.Kind == SectionKind.None;

    private static SelfCostReductionFamily Family => FamilyRegistry.Reader<SelfCostReductionFamily>();

    /// <summary>The game of a whole card's cost line, for the whole-card kit.</summary>
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new SelfCostReductionProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    /// <summary>The same at four seats, where each opponent counts for undaunted (CR 702.125a).</summary>
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLineAtFourSeats(string name) => PlayCard(name, Variant.Plain, seats: 4);

    [Fact]
    public void TheCitationsOfTheFamilysLinesRoundTrip()
    {
        Family.PlayedCards().Should().NotBeEmpty();
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = AffinityP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = UndauntedP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = PerP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TotalP)]
    public Task Baseline_EveryReadingTakesOffExactlyWhatItCounts(LineReading reading) =>
        ProofRunner.For(new SelfCostReductionProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(AffinityP)]
    [InlineData(UndauntedP)]
    [InlineData(PerP)]
    [InlineData(TotalP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = AffinityP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = UndauntedP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PerP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TotalP)]
    public Task ControlChange_WhatYouControlCountsWhoeverOwnsIt(string partition) =>
        new SelfCostReductionProof().Sweep(partition, Variant.ControlChange, (name, v) => PlayCard(name, v), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(AffinityP)]
    [InlineData(UndauntedP)]
    [InlineData(PerP)]
    [InlineData(TotalP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = AffinityP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = UndauntedP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PerP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TotalP)]
    public Task ThreeSeats_TheCasterCountsAlone(string partition) =>
        new SelfCostReductionProof().Sweep(partition, Variant.ThreeSeats, (name, v) => PlayCard(name, v), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(AffinityP)]
    [InlineData(UndauntedP)]
    [InlineData(PerP)]
    [InlineData(TotalP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = AffinityP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = UndauntedP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = PerP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TotalP)]
    public Task Copy_TokenCopiesCount(string partition) =>
        new SelfCostReductionProof().Sweep(partition, Variant.Copy, (name, v) => PlayCard(name, v), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(AffinityP)]
    [InlineData(UndauntedP)]
    [InlineData(PerP)]
    [InlineData(TotalP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = AffinityP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = UndauntedP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PerP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TotalP)]
    public Task LastKnownInformation_ThePaidSpellStandsAndTheNextOneCostsMore(string partition) =>
        new SelfCostReductionProof().Sweep(partition, Variant.SourceLeaves, (name, v) => PlayCard(name, v), output);

    private static async Task PlayCard(string name, Variant variant, int seats = 2)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var frame = SelfCostGames.Frame(line.Reading);
            var undaunted = line.Parameters == SelfCostReductionFamily.UndauntedPartition;
            if (undaunted && variant == Variant.SourceLeaves) seats = Math.Max(seats, 3);
            await PlayLine(name, frame, variant, seats);
            // CR 118.7c: more counted than the generic part holds leaves the coloured symbols to pay.
            if (variant == Variant.Plain && !undaunted) await PlayBeyondTheGeneric(name, frame, seats);
        }
    }

    private static async Task PlayLine(string name, CostModifierDef frame, Variant variant, int seats)
    {
        // Two of the counted kind, or one where the printed generic part holds no more (CR 601.2f).
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = ManaCost.Parse(row.ManaCost!);
        var board = SelfCostGames.Board.Standard;
        if (!printed.HasX && printed.Generic - SelfCostGames.Expected(frame, board, seats) < 1) board = board with { Yours = 1 };
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        var you = table.You;
        var counted = SelfCostGames.SetUp(game, frame, board, you, table.Owner,
            ReferenceEquals(table.Owner, you) ? null : table.TakeNow);
        var hand = new Hand(game, you, name);
        var reduction = SelfCostGames.Expected(frame, board, game.Players.Count);
        var (spell, cost) = hand.Draw();
        var left = cost.Generic - reduction;
        left.Should().BeGreaterThan(0, $"the board of {name} leaves generic mana to be short of");

        (await hand.Cast(spell, cost, left - 1)).Should().BeFalse($"{name} takes off exactly {reduction}");
        spell.Zone.Should().Be(ZoneType.Hand);
        (await hand.Cast(spell, cost, left)).Should().BeTrue($"{name} takes off {reduction}");

        if (variant != Variant.SourceLeaves) return;
        // CR 601.2f, 601.2i: what was paid stays paid when the count changes; the next spell is priced by the new count.
        if (counted.Count > 0) ScenarioKit.Leave(game, counted[^1]);
        else
        {
            var concession = game.Game.ConcedeWhenNextChecked(game.Players.First(p => !ReferenceEquals(p, you)));
            game.CheckStateBasedActions();
            await concession;
        }

        spell.Zone.Should().Be(ZoneType.Stack, $"{name} stays cast");
        if (CascadeKeywordProofTests.ReadsCascade(row)) CascadeKeywordProofTests.DeclineOffers(game.Script(you));
        await game.ResolveAsync();
        // A spell that stays on the battlefield may itself be of the counted kind: it goes, so only the change above counts.
        if (spell.Zone == ZoneType.Battlefield) ScenarioKit.Leave(game, spell, ZoneType.Exile);
        var (next, price) = hand.Draw();
        (await hand.Cast(next, price, left)).Should().BeFalse($"one thing counted is gone, so {name} costs more");
    }

    private static async Task PlayBeyondTheGeneric(string name, CostModifierDef frame, int seats)
    {
        var printed = ManaCost.Parse(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        var coloured = printed.White + printed.Blue + printed.Black + printed.Red + printed.Green;
        if (coloured == 0 || printed.HasX) return;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        SelfCostGames.SetUp(game, frame, new SelfCostGames.Board(printed.Generic + 2, 0, 0), game.Alice, game.Alice);
        var hand = new Hand(game, game.Alice, name);
        var (spell, cost) = hand.Draw();

        (await hand.Cast(spell, cost, 0, short1: true)).Should().BeFalse($"{name}'s coloured mana is not lowered");
        (await hand.Cast(spell, cost, 0)).Should().BeTrue($"{name} costs its coloured mana alone");
    }

    /// <summary>The casts of one card in one game: what the card's own lines ask for to be cast at all is set up once.</summary>
    private sealed class Hand
    {
        private const int AnnouncedX = 6;
        private readonly TestGame _game;
        private readonly Player _you;
        private readonly string _name;
        private object[] _targets = [];

        internal Hand(TestGame game, Player you, string name)
        {
            (_game, _you, _name) = (game, you, name);
            game.SetTurn(you);
        }

        /// <summary>A copy of the card in hand, and its printed cost with any X already announced as generic mana.</summary>
        internal (Card Spell, ManaCost Cost) Draw()
        {
            var card = (Card)_game.Place(_you, _name, ZoneType.Hand);
            // The targets of an earlier cast may be gone, so each card drawn has its own.
            _targets = TargetsFor(_game, _you, EmbeddedCardRepository.Shared.GetByName(_name)!.OracleText ?? "");
            var cost = ManaCost.Parse(EmbeddedCardRepository.Shared.GetByName(_name)!.ManaCost!);
            return (card, cost.HasX ? cost.WithXPaid(AnnouncedX) : cost);
        }

        internal async Task<bool> Cast(Card spell, ManaCost cost, int generic, bool short1 = false)
        {
            var colours = string.Concat(new[] { (cost.White, "W"), (cost.Blue, "U"), (cost.Black, "B"), (cost.Red, "R"), (cost.Green, "G") }
                .SelectMany(p => Enumerable.Repeat($"{{{p.Item2}}}", p.Item1)));
            if (short1) colours = colours[..^3];
            var funds = (generic > 0 ? $"{{{generic}}}" : "") + colours;
            if (ManaCost.Parse(EmbeddedCardRepository.Shared.GetByName(_name)!.ManaCost!).HasX) _game.Script(_you).QueueX(AnnouncedX);
            return await SelfCostGames.TryCast(_game, _you, spell, funds.Length == 0 ? "{0}" : funds, _targets);
        }

        private static object[] TargetsFor(TestGame game, Player you, string text)
        {
            var foe = game.Players.First(p => !ReferenceEquals(p, you));
            if (text.Contains("target attacking or blocking creature", StringComparison.Ordinal))
            {
                var attacker = (Permanent)game.Place(you, "Grizzly Bears");
                attacker.ClearSummoningSickness();
                LiveAttack.Declare(you, foe, attacker);
                return [attacker];
            }

            if (text.Contains("Return up to two target cards from your graveyard", StringComparison.Ordinal))
                return [game.Place(you, "Forest", ZoneType.Graveyard), game.Place(you, "Grizzly Bears", ZoneType.Graveyard)];
            if (text.Contains("two target creatures", StringComparison.Ordinal))
                return [game.Place(foe, "Grizzly Bears"), game.Place(foe, "Grizzly Bears")];
            if (text.Contains("Return target artifact", StringComparison.Ordinal))
                return [game.Place(foe, "Darksteel Relic")];
            if (text.Contains("Counter target spell", StringComparison.Ordinal))
                return [game.PushSpell(foe, game.Place(foe, "Shock", ZoneType.Hand))];
            if (text.Contains("Target creature gets", StringComparison.Ordinal))
                return [game.Place(foe, "Grizzly Bears")];
            return [];
        }
    }
}
