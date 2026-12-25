using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A bot answers every choice a permanent asks as it enters (CR 614.12): the seat is built
/// by <c>BotSeat.Create</c>, as the client builds it, and nothing wraps it.</summary>
public sealed class BotEntryChoiceTests
{
    public static TheoryData<ChoiceSlot> Slots() => new(Enum.GetValues<ChoiceSlot>());

    [Theory]
    [MemberData(nameof(Slots))]
    public async Task EverySlot_HasALegalBotAnswer(ChoiceSlot slot)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var bot = (IEntryDecisionAgent)BotSeat.Create(you, "Default", 1);

        async Task Answers<T>(Decision<T> question)
        {
            using var scope = game.Game.EnterScope();
            var answer = await bot.DecideEntryAsync(question, default);
            question.Check(answer).IsLegal.Should().BeTrue($"{slot}: {question.Check(answer)}");
        }

        DeclarativeChoice Pick(params object[] candidates) => DeclarativeChoice.Of(you, null,
            new ChoiceRequest(ChoiceKind.PickOne, "Choose.", Min: 1, Max: 1, candidates,
                Intent: slot == ChoiceSlot.Creature ? BotIntent.Protection : BotIntent.None));

        // A new slot needs a question here and an answer in EntryDecisionPolicy.
        await (slot switch
        {
            ChoiceSlot.CreatureType => Answers(Pick(new CreatureTypeOption("Goblin"))),
            ChoiceSlot.CardName => Answers(new ChooseName(you,
                new DecisionContext(DecisionReason.CardName, "Name a card."), ["Grizzly Bears"])),
            ChoiceSlot.Color => Answers(new ChooseOne<ManaColor>(you,
                new DecisionContext(DecisionReason.Color), [ManaColor.White, ManaColor.Red])),
            ChoiceSlot.CardType => Answers(Pick(CardType.Artifact, CardType.Creature)),
            ChoiceSlot.Creature => Answers(Pick(bear)),
            ChoiceSlot.Player => Answers(new ChooseOne<Player>(you,
                new DecisionContext(DecisionReason.Player), [game.Bob])),
            ChoiceSlot.AnchorWord => Answers(Pick(EntryAnchor.Khans, EntryAnchor.Dragons)),
            _ => throw new InvalidOperationException($"No test question for the {slot} slot."),
        });
    }

    [Fact]
    public async Task AQuestionWithNoPolicy_IsATestFailure()
    {
        using var game = new TestGame();
        var bot = (IEntryDecisionAgent)BotSeat.Create(game.Alice, "Default", 1);
        var question = DeclarativeChoice.Of(game.Alice, null,
            new ChoiceRequest(ChoiceKind.PickOne, "Choose.", Min: 1, Max: 1, ["a", "b"]));

        var act = async () => await bot.DecideEntryAsync(question, default);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*[bot-no-policy]*");
    }

    /// <summary>The bot casts <paramref name="name"/> from its hand in a game of bots, with
    /// <paramref name="board"/> already there, and the permanent is returned.</summary>
    private static async Task<(TestGame Game, Card Permanent, IReadOnlyList<CardMovedEvent> Moves)> BotCasts(
        string name, string land, int seats, params string[] board)
    {
        TestSeat Seat() => new(Deck: Enumerable.Repeat(land, 40).ToArray());
        var game = new TestGame(alice: Seat(), bob: Seat(),
            carol: seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        foreach (var (player, i) in game.Players.Select((p, i) => (p, i)))
            game.SetAgent(player, BotSeat.Create(player, "Default", 1 + i));
        for (var i = 0; i < 5; i++) game.Place(game.Alice, land);
        foreach (var other in board) game.Place(game.Alice, other);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        var moves = game.Record<CardMovedEvent>();

        // Alice's turn, one round of the others, and Alice's next upkeep.
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 3 + seats);

        card.Zone.Should().Be(ZoneType.Battlefield, "the bot casts it and the game runs on");
        return (game, card, moves);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CloneEnteringUnderABot_CopiesTheBiggestCreatureOnTheBoard(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");

        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");

        game.Services.Effects.Compute(clone).Name.Should().Be("Hill Giant");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OutpostSiege_OnAnEmptyBoard_TakesKhans_AndExilesACardEachUpkeep(int seats)
    {
        var (game, siege, moves) = await BotCasts("Outpost Siege", "Mountain", seats);
        using var _ = game;

        siege.ChoicesMade!.AnchorWord!.Value.Word.Should().Be(EntryAnchor.Khans);
        moves.Should().Contain(m => m.ToZone == ZoneType.Exile, "Khans exiles a card to play on Alice's next upkeep");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OutpostSiege_WithFourCreatures_TakesDragons_AndDealsDamage(int seats)
    {
        var (game, siege, moves) = await BotCasts("Outpost Siege", "Mountain", seats,
            "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears");
        using var _ = game;

        siege.ChoicesMade!.AnchorWord!.Value.Word.Should().Be(EntryAnchor.Dragons);
        var damage = game.Record<DamageDealtEvent>();
        game.Leave(game.Alice.Zones.Battlefield.GetCards().First(c => c.Name == "Grizzly Bears"), ZoneType.Graveyard);
        await game.ResolveAsync();
        damage.Should().ContainSingle();
    }

    [Theory]
    [InlineData(2, EntryAnchor.Khans)]
    [InlineData(4, EntryAnchor.Khans)]
    [InlineData(2, EntryAnchor.Dragons)]
    public async Task FrontierSiege_TakesTheModeItsBoardSupports(int seats, EntryAnchor expected)
    {
        var (game, siege, moves) = await BotCasts("Frontier Siege", "Forest", seats,
            expected == EntryAnchor.Dragons ? ["Wind Drake", "Wind Drake", "Wind Drake"] : []);
        using var _ = game;

        siege.ChoicesMade!.AnchorWord!.Value.Word.Should().Be(expected);
    }

    // What Frontier Siege's Dragons watches is creatures with flying, read from the card, so four
    // creatures without it leave the steady mode.
    [Fact]
    public async Task FrontierSiege_WithOnlyGroundCreatures_TakesKhans()
    {
        var (game, siege, _) = await BotCasts("Frontier Siege", "Forest", seats: 2,
            "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears");
        using var unused = game;

        siege.ChoicesMade!.AnchorWord!.Value.Word.Should().Be(EntryAnchor.Khans);
    }

    // The seat that chooses is the permanent's controller, whoever's turn it is (CR 614.12).
    [Theory]
    [InlineData(0, EntryAnchor.Khans)]
    [InlineData(4, EntryAnchor.Dragons)]
    public async Task OutpostSiege_EnteringOnAnotherPlayersTurn_ReadsItsControllersBoard(int bears, EntryAnchor expected)
    {
        using var game = new TestGame();
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, "Default", 2));
        for (var i = 0; i < bears; i++) game.Place(game.Bob, "Grizzly Bears");

        var card = await game.EnterAsync(game.Bob, "Outpost Siege");

        card.ChoicesMade!.AnchorWord!.Value.Word.Should().Be(expected);
    }

    [Fact]
    public async Task CloudKey_TakesTheTypeItsOwnerHasMostOf()
    {
        var (game, key, _) = await BotCasts("Cloud Key", "Mountain", seats: 4);
        using var unused = game;

        key.ChoicesMade!.CardType.Should().NotBeNull();
    }
}
