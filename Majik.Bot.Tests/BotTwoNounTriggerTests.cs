using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 352462103: bots play the cards whose triggers name two nouns, in whole turns, at two and four
/// seats. The triggers ask nothing of a seat; Liliana's activation targets only the bot's own permanents, never its
/// source.</summary>
[Trait("Category", "Guard")]
public sealed class BotTwoNounTriggerTests
{
    private static readonly string[] Deck =
    [
        .. Enumerable.Repeat("Plains", 8), .. Enumerable.Repeat("Swamp", 8), .. Enumerable.Repeat("Indelicate Healer", 4),
        .. Enumerable.Repeat("Liliana the Faultless", 4), .. Enumerable.Repeat("Skemfar Avenger", 4),
        .. Enumerable.Repeat("Elvish Warrior", 4), .. Enumerable.Repeat("Raging Goblin", 4),
    ];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotsPlayTheCards(int seats)
    {
        var seat = new TestSeat(Deck: Deck);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats > 2 ? seat : null, dave: seats > 3 ? seat : null, seed: 7);
        foreach (var player in game.Players) game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Default")));
        var aimed = new List<bool>();
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source is Permanent { Name: "Liliana the Faultless" } source)
                aimed.Add(e.Ability.Targets.Count == 1 && e.Ability.Targets[0] is Permanent target
                    && target != source && target.Controller == source.Controller);
        });

        var result = await game.PlayFromStartAsync(turns: 6 * seats);

        result.Should().NotBeNull();
        game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().Concat(p.Zones.Graveyard.GetCards()))
            .Select(c => c.Name).Should().Contain(["Indelicate Healer", "Liliana the Faultless", "Skemfar Avenger"]);
        aimed.Should().OnlyContain(ok => ok);
    }
}
