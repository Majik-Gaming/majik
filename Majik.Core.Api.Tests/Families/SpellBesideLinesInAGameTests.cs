using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell paragraph read beside the card's other lines (<see cref="SpellLineFamily"/>): every printed line of each
/// such card has its effect in a player's game, one that refuses unproved cards. The cards are the ones the removal and
/// graveyard families read that print more than that line and that a player can play, so a new one is played without a new
/// test. A line this class does not know how to play fails, so a card with more text cannot pass unnoticed.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class SpellBesideLinesInAGameTests
{
    [GeneratedRegex(@"\ACycling (?<cost>(\{[^}]+\})+)")]
    private static partial Regex Cycling();

    [GeneratedRegex(@"\AConvoke\b")]
    private static partial Regex Convoke();

    [GeneratedRegex(@"\AReinforce (?<count>\d+)—(?<cost>(\{[^}]+\})+)")]
    private static partial Regex Reinforce();

    [GeneratedRegex(@"\AIf you control a (?<land>\w+), you may pay (?<life>\d+) life rather than pay this spell's mana cost\.")]
    private static partial Regex PayLife();

    private static readonly string[] FamilyNames =
        [TargetedRemovalSpellFamily.FamilyName, GraveyardReturnSpellFamily.FamilyName];

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in FamilyNames.SelectMany(f => FamilyRegistry.LineFamily(f).PlayedCards()).Distinct()
                     .Where(name => Lines(name).Count > 1 && Proved(name))
                     .Order(StringComparer.Ordinal))
            data.Add(name);
        return data;
    }

    // A card whose record proves every line is one a player's game deals (#4884).
    private static bool Proved(string name) =>
        CardRecords.All.TryGetValue(name, out var record) && record.Lines.Count > 0 && record.Lines.All(line => line.IsProved);

    private static IReadOnlyList<PrintedLine> Lines(string name) =>
        [.. PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Where(l => l.Number > 0)];

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedLineHasItsEffect(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var line in Lines(name))
        {
            if (Cycling().Match(line.Text) is { Success: true } cycling) await Cycles(name, cycling.Groups["cost"].Value);
            else if (Convoke().IsMatch(line.Text)) await Convokes(row);
            else if (Reinforce().Match(line.Text) is { Success: true } reinforce)
                await Reinforces(name, int.Parse(reinforce.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    reinforce.Groups["cost"].Value);
            else if (PayLife().Match(line.Text) is { Success: true } pay)
                await PaysLife(row, pay.Groups["land"].Value, int.Parse(pay.Groups["life"].Value, System.Globalization.CultureInfo.InvariantCulture));
            else if (line.Text == "Create a Clue token.") await CreatesAClue(row);
            else if (new TargetedRemovalSpellFamily().Read(row, line.Text) is not null)
                await TargetedRemovalSpellGame.Plays(name, Variant.Plain);
            else if (new GraveyardReturnSpellFamily().Read(row, line.Text) is not null)
                await GraveyardReturnSpellGame.Plays(name, Variant.Plain);
            else throw new InvalidOperationException($"{name} prints a line with no game here: {line.Text}");
        }
    }

    private static async Task Cycles(string name, string cost)
    {
        using var game = new TestGame(alice: new(Deck: [name, "Forest"]), playersGame: true);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Single(c => c.Name == name);
        game.Place(game.Alice, card, ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, SpellLines.Mana(cost));

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.77a: discarded for its reinforce cost, it puts that many +1/+1 counters on the target creature.
    private static async Task Reinforces(string name, int count, string cost)
    {
        using var game = new TestGame(alice: new(Deck: [name]), playersGame: true);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(game.Alice, card, ZoneType.Hand);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var reinforce = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        game.AddMana(game.Alice, SpellLines.Mana(cost));
        game.Script(game.Alice).QueueTargets([creature]);

        (await game.ActivateAsync(game.Alice, reinforce)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 118.9: the life is paid in place of the mana, and the spell resolves.
    private static async Task PaysLife(CardEntity row, string land, int life)
    {
        using var game = new TestGame(alice: new(Deck: [row.Name]), playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.Place(you, land);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var before = you.LifeTotal;
        CastOption way;
        using (game.Game.EnterScope())
            way = CastOptions.Candidates(you, game.Context()).Single(o => ReferenceEquals(o.Card, card) && o.Alternative is not null);
        game.Script(you).QueueTargets([target]);

        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AlternativeCost: way.Alternative, AdditionalCosts: way.Additional))).Should().BeTrue($"{row.Name} is cast");
        await game.ResolveAsync();

        you.LifeTotal.Should().Be(before - life);
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static async Task CreatesAClue(CardEntity row)
    {
        using var game = new TestGame(alice: new(Deck: [row.Name]), playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        game.AddMana(you, SpellLines.Mana(row.ManaCost));

        var returned = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        (await game.CastAsync(you, card, returned)).Should()
            .BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();

        you.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken)
            .Which.HasSubtype(CardSubtype.Clue).Should().BeTrue();
    }

    // CR 702.51a: a creature of one of the cost's colours is tapped for that pip and mana pays the rest. The spell then
    // does what its paragraph says.
    private static async Task Convokes(CardEntity row)
    {
        using var game = new TestGame(alice: new(Deck: [row.Name]), playersGame: true);
        var (you, foe) = (game.Alice, game.Bob);
        var card = you.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(you, card, ZoneType.Hand);
        var mana = SpellLines.Mana(row.ManaCost);
        var (pip, helper) = mana.Contains('W') ? ('W', "Soul Warden") : ('B', "Walking Corpse");
        var creature = (Permanent)game.Place(you, helper);

        var removal = new TargetedRemovalSpellFamily().Read(row, Lines(row.Name)[^1].Text);
        object target;
        if (removal is not null)
        {
            game.SetTurn(foe, StepStateType.DeclareBlockers);
            var attacker = (Permanent)game.Place(foe, "Grizzly Bears");
            using (game.Game.EnterScope()) LiveAttack.Declare(foe, you, attacker);
            target = attacker;
        }
        else
        {
            game.SetTurn(you);
            target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        }

        game.AddMana(you, mana.Remove(mana.IndexOf(pip), 1));
        game.Script(you).QueueTargets([target]);
        (await game.ActAsync(you, new PriorityAction.CastSpell(
            card, [], AdditionalCosts: [new ConvokeAdditionalCost(card, [creature])]))).Should().BeTrue($"{row.Name} is cast");
        creature.IsTapped.Should().BeTrue("it convoked");
        you.ManaPool.IsEmpty.Should().BeTrue("mana paid the rest");
        await game.ResolveAsync();

        var moved = (Card)target;
        if (removal is null) moved.Zone.Should().Be(ZoneType.Hand);
        else moved.Zone.Should().Be(TargetedRemovalSpellFamily.PartitionOf(removal) == TargetedRemovalSpellFamily.Exiles
            ? ZoneType.Exile : ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }
}
