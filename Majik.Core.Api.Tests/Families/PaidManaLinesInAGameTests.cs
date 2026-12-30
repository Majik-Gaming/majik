using Majik.Core.Api.Tests.WholeCards;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A fixed mana ability activated by paying mana (CR 605.1a, 602.2b). Play the printed price, each output,
/// and any tap, sacrifice or turn limit. The older Dragon pair spends only on Dragon spells and abilities.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("pay-and-tap-for-mana")]
public sealed class PaidManaLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new PaidManaLinesInAGameTests().EveryPaidManaLine_TakesOneMana_AndAddsExactlyThePrintedMana(name));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("pay-and-tap-for-mana");

    public static TheoryData<string> Cards() => Family.Cards();

    // A limit of the chosen type is played only on a card built from its definition: a hand-written factory keeps its own.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        !line.RecordText.Contains("of the chosen type", StringComparison.Ordinal) || !FamilyCards.HandWritten(card.Name);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryPaidManaLine_TakesOneMana_AndAddsExactlyThePrintedMana(string name)
    {
        foreach (var line in Family.LinesOf(name))
        {
            if (line.Parameters.StartsWith("1;any two colors;", StringComparison.Ordinal))
                await PlayRestrictedPairs(name);
            else if (PricedManaGames.Plays(line.Text))
                await PricedManaGames.Play(name, line.Text);
            else
                await FixedManaOutputGames.Play(name, line.Text);
        }
    }

    private static async Task PlayRestrictedPairs(string name)
    {
        var choices = TapForManaFamily.AnyTwoColors;

        foreach (var choice in choices)
        // Paid with colourless mana, and with mana of a colour it does not add.
        foreach (var paidWith in new[] { "C", "W", "U", "B", "R", "G" })
        {
            var mana = ManaCost.Parse(choice);
            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name);
            var ability = Paid(card, mana);
            game.AddMana(game.Alice, paidWith);

            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, ability));

            var snow = card.Supertypes.Contains(CardSupertype.Snow);
            game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(mana, snow),
                $"{name} takes the {{{paidWith}}} for {{1}} and adds exactly {choice} (CR 605.1a, 107.4b)");
            game.Alice.ManaPool.Units.Should().OnlyContain(unit => unit.Restriction != null,
                $"{name} restricts its mana exactly when the line does (CR 106.6)");
            card.IsTapped.Should().BeTrue("{T} is part of the cost (CR 107.5)");
            card.Zone.Should().Be(ZoneType.Battlefield);
            game.Services.Stack.GetAll().Should().BeEmpty("a mana ability does not use the stack (CR 605.3b)");
            (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20));
            game.Bob.ManaPool.IsEmpty.Should().BeTrue();

            // Tapped, it does nothing more, mana to pay or not (CR 602.5b).
            game.AddMana(game.Alice, "C");
            var before = game.Alice.ManaPool;
            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, ability));
            game.Alice.ManaPool.Should().Be(before, $"{name} is tapped");
        }

        // With nothing to pay {1}, the cost cannot be paid: nothing happens (CR 602.2b, 118.3).
        foreach (var mana in choices.Select(ManaCost.Parse))
        {
            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name);
            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Paid(card, mana)));
            game.Alice.ManaPool.IsEmpty.Should().BeTrue($"{name} is not paid for: it adds nothing");
            card.IsTapped.Should().BeFalse();
        }

        // It adds for {1} what the line prints and nothing else, and what it
        // adds for {T} alone is another line's (a land's "{T}: Add {C}.").
        using (var game = new TestGame())
        {
            var card = (Permanent)game.Place(game.Alice, name);
            card.Abilities.OfType<ManaAbility>().Where(a => a.ExtraCost is not null || a.HasAdditionalCost)
                .Select(a => a.ManaGenerated).Should().BeEquivalentTo(choices.Select(ManaCost.Parse),
                    $"{name} adds the printed pairs for {{1}} and nothing else for a cost");
            var free = card.Abilities.OfType<ManaAbility>().Where(a => a.ExtraCost is null && !a.HasAdditionalCost).ToList();
            var freeLines = TapForManaLinesInAGameTests.Family.LinesOf(name).SelectMany(l => TapForManaFamily.OptionsOf(l.Parameters)).ToList();
            free.Select(a => a.ManaGenerated).Should().BeEquivalentTo(freeLines.Select(ManaCost.Parse),
                $"{name} prints {(freeLines.Count == 0 ? "no \"{T}: Add\" without a mana cost" : "\"{T}: Add\" for " + string.Join(", ", freeLines) + " only")}");
        }
    }

    private static ManaAbility Paid(ICard card, ManaCost mana) =>
        card.Abilities.OfType<ManaAbility>().Where(a => a.ManaGenerated == mana && a.ExtraCost is not null)
            .Should().ContainSingle($"{card.Name} has one mana ability that adds this mana for a cost").Subject;
}
