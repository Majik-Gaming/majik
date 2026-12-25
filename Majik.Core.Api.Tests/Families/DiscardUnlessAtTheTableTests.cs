using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Discard two cards unless you discard a [kind] card" as the client plays it: what the other players see while
/// the question stands, a saved game played again, and a copy of the game.</summary>
public sealed class DiscardUnlessAtTheTableTests
{
    private const string Wrench = "Wrench Mind";

    private static readonly string[] BobsHand = ["Mind Stone", "Grizzly Bears", "Hill Giant"];

    private static LiveTable Table()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Wrench], Battlefield: ["Swamp", "Swamp"]), new Seat(Hand: BobsHand), new Seat(), new Seat());
        // A replayed game is built again, so the opening hands stay in it.
        table.KeepOpeningHands = true;
        return table;
    }

    // Test 48 and the hidden hand (CR 400.2, 402.3): at Bob's question the others see only how many cards Bob holds, and a
    // game saved there, or anywhere around it, plays again to the same cards.
    [Fact]
    public async Task AtTheQuestion_TheOthersSeeNoCard_AndASavedGameReplaysIt()
    {
        var table = Table();
        using var live = table.Facade;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, Wrench);
        table.PreferTargets.Add(table.Bob.Id);
        var saves = new List<(GameSnapshot Save, string[] Hand, string[] Graveyard)>();
        var atTheQuestion = new List<(GameStateDto? View, int Held)>();
        table.Observe = prompt =>
        {
            saves.Add((live.SaveSnapshot(), Names(table.Bob, ZoneType.Hand), Names(table.Bob, ZoneType.Graveyard)));
            if (prompt.PlayerId == table.Bob.Id && DiscardChoiceInAGameTests.IsDiscardQuestion(prompt))
                atTheQuestion.Add((live.GetStateFor(table.Alice.Id), table.Bob.Zones.Hand.Count));
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        atTheQuestion.Should().NotBeEmpty();
        var bobs = atTheQuestion[0].View!.Players.Single(p => p.Id == table.Bob.Id).Hand.Cards;
        bobs.Should().HaveCount(atTheQuestion[0].Held)
            .And.NotContain(c => BobsHand.Contains(c.Name) || c.Name == "Wastes");
        table.Prompts.Where(p => p.PlayerId != table.Bob.Id && DiscardChoiceInAGameTests.IsDiscardQuestion(p)).Should().BeEmpty();
        Names(table.Bob, ZoneType.Graveyard).Should().Equal("Mind Stone");

        var from = saves.FindIndex(s => s.Graveyard.Length > 0) - 2;
        foreach (var (save, hand, graveyard) in saves.Skip(Math.Max(0, from)).Take(4))
        {
            using var replay = await GameFacade.FromSnapshot(
                JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!, () => Table().Facade)
                .WaitAsync(HangGuard.Bound);
            var bob = replay.Seats.Single(p => p.Name == table.Bob.Name);
            Names(bob, ZoneType.Hand).Should().BeEquivalentTo(hand);
            Names(bob, ZoneType.Graveyard).Should().BeEquivalentTo(graveyard);
        }
    }

    // CR 608.2d: the player is told at the question what choosing none means, and at the next ones that it is a discard.
    [Fact]
    public async Task TheQuestionsSayWhatIsDiscarded_AndWhatChoosingNoneMeans()
    {
        var table = Table();
        using var live = table.Facade;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, Wrench);
        table.PreferTargets.Add(table.Bob.Id);
        table.ChoiceAnswer = prompt => prompt is { ChoiceView: { Min: 0 } choice }
            ? new Majik.Core.Api.Commands.ChoiceCommand(choice.Kind, []) : null;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        table.Prompts.Where(p => p.PlayerId == table.Bob.Id && p.ChoiceView is not null).Select(p => (p.Label, p.ChoiceView!.Min))
            .Should().Equal(("Choose an artifact card to discard, or choose none to discard two cards", 0),
                ("Choose a card to discard (2 to go)", 1), ("Choose a card to discard", 1));
        table.Bob.Zones.Graveyard.Count.Should().Be(2);
    }

    private static string[] Names(Majik.Core.Players.Player player, ZoneType zone) =>
        [.. player.Zones.GetZone(zone).GetCards().Select(c => c.Name)];

    // Test 48: a copy of the game taken with the spell on the stack discards there and leaves the game alone.
    [Fact]
    public async Task AForkDiscardsInItsOwnHands()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        foreach (var name in BobsHand) game.Place(game.Bob, name, ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Wrench, "BB", game.Bob);

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Game.Services.Stack, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            fork.Game.Players[1].Zones.Graveyard.Count.Should().BeGreaterThan(0);
        }

        game.Bob.Zones.Hand.Count.Should().Be(3);
        game.Bob.Zones.Graveyard.Count.Should().Be(0);
    }
}
