using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Records = Majik.Core.Api.Tests.DeckValidation.DeckValidation;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik.project#124 — the family of printed lines that are wholly "{T}: Add
/// [mana]." (CR 605.1a): one colour, a choice of colours, more than one mana
/// of fixed colours, or one mana of any color. Every card with a definition
/// that prints such a line is played in a real game: each printed choice
/// adds exactly that mana and taps the permanent, nothing else is offered
/// for free, and a creature that came under its controller's control this
/// turn cannot pay (CR 302.6). What a mana ability is and does beyond the
/// card (no stack, the mana pays for what it can, it empties, the third
/// player) is <see cref="TapForManaFamilyInAGameTests"/>; together they are
/// the <c>family:tap-for-mana(…)</c> proof of the card's done record. A new
/// card of such a line is picked up from the card data.
/// <para>The reader takes whole lines only. The creature spell restriction is played by
/// <see cref="RestrictedTapManaInAGameTests"/>. Lines with additional costs, damage riders, other spending scopes
/// or counted amounts have their own proofs.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("tap-for-mana")]
public sealed class TapForManaLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet, sorted by name, each value
    /// starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Mirrex"] = "#4954 a game builds it with no \"{T}: Add {C}.\" ability",
        ["Spire of Industry"] = "#4954 a game builds it with no \"{T}: Add {C}.\" ability",
    };

    /// <summary>The family: the reader and the render are the engine's.</summary>
    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("tap-for-mana");

    public static TheoryData<string> Cards() => Family.Cards();

    // A printed typed restriction can be proved even when a separate activation of the card is still open.
    private static bool Selects(CardEntity card) => FamilyCards.Rows().Contains(card)
        || PrintedLines.Of(card).Any(line => Family.Read(card, line.RecordText) is { } read
            && TapForManaFamily.PartitionOf(read) == TapForManaFamily.CreatureSpellMana);

    /// <summary>The mana of each choice a line prints, as a mana string: "G"; "B", "G", "U"; "CC"; the five
    /// colours for "any color".</summary>
    private static IReadOnlyList<string> Options(FoundLine line) => TapForManaFamily.OptionsOf(line.Parameters);

    /// <summary>The lines before a creature's first LEVEL band (CR 711.2): a line
    /// under a band is the creature's only while it has the levels, so a
    /// level-0 game does not have it. The leveler's own test proves those.</summary>
    // "Of the chosen color" is played only on a card built from its definition: a hand-written factory keeps its own.
    private static bool Plays(CardEntity card, PrintedLine line) =>
        (!line.RecordText.Contains("of the chosen color", StringComparison.Ordinal) || !FamilyCards.HandWritten(card.Name))
        && PrintedLines.Of(card).TakeWhile(l => !LevelBand.IsMatch(l.RecordText)).Any(l => l.Number == line.Number);

    private static readonly Regex LevelBand = new(@"LEVEL \d", RegexOptions.CultureInvariant);

    /// <summary>The mana abilities of a permanent whose whole cost is {T} and
    /// whose mana is fixed and unrestricted: what a family line builds.</summary>
    private static List<ManaAbility> Free(ICard card) =>
        card.Abilities.OfType<ManaAbility>()
            .Where(a => a.TapsAsCost && a.ExtraCost is null && !a.HasAdditionalCost && a.SpendRestriction is null && !a.IsDynamic)
            .ToList();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryTapForManaLine_AddsExactlyThePrintedMana_AndTapsItsPermanent(string name) => Plays(name, Variant.Plain);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    /// <summary>The family's games of one card, under a generated scenario.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = Family.LinesOf(name).ToList();
        foreach (var line in lines.Where(l => TapForManaFamily.PartitionOf(l.Reading) == TapForManaFamily.CreatureSpellMana))
            await RestrictedTapManaInAGameTests.PlayPrintedLine(name, variant, line.Parameters);

        foreach (var line in lines.Where(l => TapForManaFamily.PartitionOf(l.Reading) == TapForManaFamily.CountedColorMana))
        {
            if (line.Parameters == CommanderCountedTapManaInAGameTests.CountWords)
                await CommanderCountedTapManaInAGameTests.PlaysCountedLine(name, variant);
            else
                await BeaconManaInAGameTests.PlaysCountedLine(name, variant);
        }

        if (lines.Any(l => TapForManaFamily.PartitionOf(l.Reading) == TapForManaFamily.ChosenColorMana))
            await PlaysChosenColor(name, variant);

        var printed = lines.Where(l => TapForManaFamily.PartitionOf(l.Reading) != TapForManaFamily.CreatureSpellMana)
            .SelectMany(Options).ToList();
        if (printed.Count == 0) return;
        printed.Should().OnlyHaveUniqueItems($"{name} prints each choice once");
        var snow = IsSnow(row);

        foreach (var option in printed)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var you = table.You;
            var card = table.Put(name);
            OtherLines.Answer(game, row, you, table.Foe);
            var mana = ManaCost.Parse(option);
            var ability = Free(card).Where(a => a.ManaGenerated == mana).ToList();
            ability.Should().ContainSingle($"{name} prints \"{{T}}: Add\" with {option} once");

            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(card, ability[0])))
                .Should().BeTrue($"{name} taps for {option}");

            you.ManaPool.Counts.Should().Be(ManaCounts.Of(mana, snow), $"{name} adds exactly {option} (CR 605.1a, 106.4)");
            card.IsTapped.Should().BeTrue("{T} is the cost (CR 107.5)");
            card.Zone.Should().Be(ZoneType.Battlefield);
            game.Services.Stack.GetAll().Where(o => o is not ITriggeredAbility)
                .Should().BeEmpty("a mana ability does not use the stack (CR 605.3b)");
            foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
                other.ManaPool.IsEmpty.Should().BeTrue("only its controller gets the mana (CR 109.5)");
            game.Players.Should().OnlyContain(p => p.LifeTotal == 20, "the line costs and does nothing else");

            // Tapped, it pays {T} for nothing more (CR 107.5, 602.5b). The game
            // drops such an activation without a word: the pool says so.
            foreach (var again in card.Abilities.OfType<IManaAbility>().Where(a => a.TapsAsCost).ToList())
                await game.ActAsync(you, new PriorityAction.ActivateManaAbility(card, again));
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(mana, snow), $"{name} is tapped: no ability of it with {{T}} in its cost adds mana");
        }

        // Nothing the card does not print: when every "{T}: Add" line of the
        // card is the family's, these are all its free mana abilities.
        var otherTapLine = Records.Lines(row).Any(l => l.Line > 0
            && l.Text.Contains("{T}: Add", StringComparison.Ordinal) && !Family.Reads(row, l.Text));
        using (var whole = Table.New(variant))
        {
            var free = Free(Table.Of(whole).Put(name)).Select(a => a.ManaGenerated).ToList();
            if (!otherTapLine)
                free.Should().BeEquivalentTo(printed.Select(ManaCost.Parse), $"{name} taps for what it prints and nothing else");
        }

        await ACreatureThatJustArrived_CannotPay(row, variant);
    }

    /// <summary>CR 106.5, 607.2d — "of the chosen color": the color is chosen as the permanent enters, so each color is a
    /// game of its own and the permanent enters by a real move. A token copy makes its own choice (CR 614.12).</summary>
    private static async Task PlaysChosenColor(string name, Variant variant)
    {
        foreach (var (color, other, symbol) in new[]
        {
            (ManaColor.White, ManaColor.Blue, "W"), (ManaColor.Blue, ManaColor.Black, "U"), (ManaColor.Black, ManaColor.Red, "B"),
            (ManaColor.Red, ManaColor.Green, "R"), (ManaColor.Green, ManaColor.White, "G"),
        })
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var you = table.You;
            var copy = variant == Variant.Copy;
            game.Script(table.Owner).QueueChoice(_ => [copy ? other : color]);
            var card = (Permanent)await game.EnterAsync(table.Owner, name);
            if (copy || !ReferenceEquals(table.Owner, you))
            {
                if (copy) game.Script(you).QueueChoice(_ => [color]);
                card = table.TakeNow(card);
            }
            game.Script(you).DiscardQueuedAnswers();
            if (card.IsTapped) card.Untap();
            card.ClearSummoningSickness();

            var ability = card.Abilities.OfType<ChosenColorManaAbility>().Should().ContainSingle($"{name} prints the line once").Subject;
            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(card, ability))).Should().BeTrue($"{name} taps for {symbol}");

            var mana = ManaCounts.Of(ManaCost.Parse(symbol));
            you.ManaPool.Counts.Should().Be(mana, $"{name} adds one mana of the color chosen as it entered (CR 607.2d)");
            card.IsTapped.Should().BeTrue("{T} is the cost (CR 107.5)");
            game.Services.Stack.GetAll().Where(o => o is not ITriggeredAbility)
                .Should().BeEmpty("a mana ability does not use the stack (CR 605.3b)");
            foreach (var seat in game.Players.Where(p => !ReferenceEquals(p, you)))
                seat.ManaPool.IsEmpty.Should().BeTrue("only its controller gets the mana (CR 109.5)");
            game.Players.Should().OnlyContain(p => p.LifeTotal == 20, "the line costs and does nothing else");

            await game.ActAsync(you, new PriorityAction.ActivateManaAbility(card, ability));
            you.ManaPool.Counts.Should().Be(mana, "a tapped permanent makes no more mana (CR 107.5)");
        }
    }

    /// <summary>CR 107.4h — a snow permanent's mana is snow mana.</summary>
    private static bool IsSnow(CardEntity row) => row.TypeLine.StartsWith("Snow ", StringComparison.Ordinal)
        || row.TypeLine.Contains(" Snow ", StringComparison.Ordinal);

    /// <summary>CR 302.6 — a creature's {T} ability cannot be activated unless
    /// it has been under its controller's control since their most recent turn
    /// began; haste lifts that (CR 702.10c). A land or an artifact that is no
    /// creature pays at once.</summary>
    private static async Task ACreatureThatJustArrived_CannotPay(CardEntity row, Variant variant)
    {
        // A permanent whose own text changes how it enters is that line's to prove.
        if ((row.OracleText ?? "").Contains("enters", StringComparison.Ordinal)) return;
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var you = table.You;
        // Cast or entering for a card of your own; taken or copied now under those scenarios.
        var card = variant is Variant.ControlChange or Variant.Copy ? table.Arrive(row.Name) : (Permanent)game.Enter(you, row.Name);
        var ability = Free(card).First();
        var creature = row.TypeLine.Contains("Creature", StringComparison.Ordinal);
        var haste = row.ScryfallKeywords.Contains("Haste", StringComparer.OrdinalIgnoreCase);
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(card, ability));
        if (creature && !haste)
        {
            you.ManaPool.IsEmpty.Should().BeTrue($"{row.Name} came under its controller's control this turn (CR 302.6)");
            card.IsTapped.Should().BeFalse();
        }
        else
        {
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(ability.ManaGenerated, IsSnow(row)),
                $"{row.Name} pays {{T}} the turn it arrives ({(creature ? "haste, CR 702.10c" : "CR 302.6 is about creatures")})");
            card.IsTapped.Should().BeTrue();
        }
    }
}
