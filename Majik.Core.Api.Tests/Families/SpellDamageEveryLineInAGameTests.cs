using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every printed line of each card <see cref="SpellDamageRecipientsInAGameTests.Cards"/> names has its effect in a
/// player's game, one that refuses unproved cards: the card is built by name from a library, and each line its printed text
/// holds is played. A line this class does not know how to play fails, so a card with more text cannot pass unnoticed.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class SpellDamageEveryLineInAGameTests
{
    [GeneratedRegex(@"\A.+ deals (?<amount>X|[0-9]+) damage to (?<who>[^.]+)\.\z")]
    private static partial Regex Damage();

    [GeneratedRegex(@"\ACycling (?<cost>(\{[^}]+\})+)")]
    private static partial Regex Cycling();

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in SpellDamageRecipientsInAGameTests.Cards) data.Add(name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryPrintedLineHasItsEffect(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = row.OracleText!.Split('\n');
        foreach (var line in lines)
        {
            if (Damage().Match(line) is { Success: true } damage) await Deals(row, damage.Groups["amount"].Value, damage.Groups["who"].Value);
            else if (Cycling().Match(line) is { Success: true } cycling) await Cycles(name, cycling.Groups["cost"].Value);
            else throw new InvalidOperationException($"{name} prints a line with no game here: {line}");
        }
    }

    /// <summary>The amount is dealt to the first thing the words name: the opponent where a player may be chosen, and else a
    /// creature the narrowing allows.</summary>
    private static async Task Deals(CardEntity row, string printed, string who)
    {
        const int x = 3;
        using var game = new TestGame(alice: new(Deck: [row.Name]), playersGame: true);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        game.Place(game.Alice, card, ZoneType.Hand);
        object target = who.Contains("player", StringComparison.Ordinal) || who.Contains("opponent", StringComparison.Ordinal)
            || who == "any target"
            ? game.Bob
            : game.Place(game.Bob, who switch
            {
                "target creature with flying" or "target white or blue creature" => "Air Elemental",
                "target nonred creature" => "Grizzly Bears",
                _ => "Wall of Stone",
            });
        var amount = printed == "X" ? x : int.Parse(printed, System.Globalization.CultureInfo.InvariantCulture);
        if (printed == "X") game.Script(game.Alice).QueueX(x);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost!.Replace("{X}", $"{{{x}}}", StringComparison.Ordinal)));
        var hits = game.Record<DamageDealtEvent>();

        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{row.Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the whole cost was paid");
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Subject;
        (hit.SourceCard, hit.Amount).Should().Be((card, amount));
        card.Zone.Should().Be(ZoneType.Graveyard);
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
}
