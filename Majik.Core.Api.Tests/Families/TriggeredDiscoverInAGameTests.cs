using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays printed discover triggers")]
public sealed class TriggeredDiscoverInAGameTests
{
    private const string Data = "Data, Exploring Humanity";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Data_SeesTheSecondDrawOffTurnEvenWhenTheFirstPredatesIt(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var hit = Top(game, "Grizzly Bears");
        var land = Top(game, "Forest");
        for (var i = 0; i < 3; i++) Top(game, "Island");
        var draws = game.Record<CardDrawnEvent>();
        var completed = game.Record<KeywordActionEvent>();

        Draw(game, game.Alice, 1);
        PutGenerated(game, game.Alice, Data);
        game.Script(game.Alice).QueueYesNo(false);
        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(new[] { 1, 2, 3 }, draws.Select(draw => draw.Ordinal));
        var discovery = Assert.Single(completed);
        Assert.Equal(KeywordActionFamilies.Discover, discovery.Action);
        Assert.Equal(4, discovery.Amount);
        Assert.Equal(ZoneType.Hand, hit.Zone);
        Assert.Equal(ZoneType.Library, land.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(int.MaxValue)]
    public void ThePrintedAmountRoundTrips(int amount)
    {
        var line = $"Whenever you draw your second card each turn, discover {amount}.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            line, TriggeredLineFamily.Host("this creature"), out _));
        Assert.Equal(new EffectDef.Discover(new QuantityDef.Fixed(amount)), frame.Effect);
        Assert.Equal(line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("Whenever you draw a card, discover 4.")]
    [InlineData("Whenever you draw your second card each turn, discover 04.")]
    [InlineData("Whenever you draw your second card each turn, discover 2147483648.")]
    [InlineData("Whenever you draw your second card each turn, you may discover 4.")]
    [InlineData("Whenever you draw your second card each turn, discover 4, then draw a card.")]
    [InlineData("When this creature dies, you may pay {4}. If you do, discover 4.")]
    public void OnlyStandaloneFixedInstructionsOnProvedEventsAreAdmitted(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _));

    [Theory]
    [InlineData("player-draws", "Whenever you draw your second card each turn")]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-death", "When this creature dies")]
    [InlineData("self-entry-or-attack", "Whenever this creature enters or attacks")]
    [InlineData("your-step", "At the beginning of your end step")]
    public async Task TheProductPlaysThePrintedAmountForTheController(string eventId, string head)
    {
        var proofs = new TriggerProductInAGameTests();
        proofs.ThePairIsInTheProductAndClaimed(eventId, head, "discover", "discover 12");
        await proofs.EachEventMakesTheInstructionHappenOnce(eventId, head, "discover", "discover 12");
        await proofs.TheControllerOfAStolenSourceGetsTheInstruction(eventId, head, "discover", "discover 12");
    }

    [Theory]
    [InlineData(false, "Grizzly Bears", true)]
    [InlineData(true, "Grizzly Bears", true)]
    [InlineData(false, "Wrath of God", false)]
    [InlineData(true, "Wrath of God", false)]
    public async Task BotsCastAUsefulPermanentAndKeepAnUnhelpfulSweeper(bool client, string name, bool casts)
    {
        using var game = Seats(4);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        PutGenerated(game, game.Alice, Data);
        var hit = Top(game, name);
        Top(game, "Island");
        Top(game, "Island");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(casts ? ZoneType.Battlefield : ZoneType.Hand, hit.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacedDrawDoesNotAdvanceTheOrdinal(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        PutGenerated(game, game.Alice, Data);
        var replacement = game.Place(game.Alice, "Pavel Chekov, First Posting");
        var hit = Top(game, "Grizzly Bears");
        Top(game, "Island");
        Top(game, "Island");
        Top(game, "Island");
        var draws = game.Record<CardDrawnEvent>();
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueMode(0);

        using (game.Game.EnterScope())
            await Fx.DrawCardsAsync(game.Alice, 2, new ResolutionContext(game.Alice, null, game.Context(), []));
        await game.ResolveAsync();
        Assert.Equal(1, Assert.Single(draws).Ordinal);
        Assert.Empty(completed);

        game.Leave(replacement, ZoneType.Exile);
        game.Script(game.Alice).QueueYesNo(false);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();
        Assert.Equal(new[] { 1, 2 }, draws.Select(draw => draw.Ordinal));
        Assert.Same(hit, Assert.Single(Assert.Single(completed).Objects));
        Assert.Equal(ZoneType.Hand, hit.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ADiscoveryExilesAndBottomsEachMissOnce(int misses)
    {
        using var game = Seats(2);
        game.SetTurn(game.Bob);
        PutGenerated(game, game.Alice, Data);
        for (var i = 0; i < misses; i++) Top(game, "Forest");
        Top(game, "Island");
        Top(game, "Island");
        var moves = game.Record<CardMovedEvent>();
        var completed = game.Record<KeywordActionEvent>();

        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Assert.Equal(misses, moves.Count(move => move is { FromZone: ZoneType.Library, ToZone: ZoneType.Exile }));
        Assert.Equal(misses, moves.Count(move => move is { FromZone: ZoneType.Exile, ToZone: ZoneType.Library }));
        Assert.Equal(misses, game.Alice.Zones.Library.Count);
        Assert.Single(completed);
    }

    private static TestGame Seats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Card PutGenerated(TestGame game, Player owner, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(printed).Card;
        Assert.NotNull(generated);
        return game.Place(owner, (Card)DefinitionBuild.Build(generated.Definition, owner), zone);
    }

    private static Card Top(TestGame game, string name)
    {
        var card = game.Place(game.Alice, name, ZoneType.Library);
        game.Alice.Zones.Library.RemoveCard(card);
        game.Alice.Zones.Library.InsertCardAt(0, card);
        return card;
    }

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Assert.Equal(count, Fx.DrawCardsForTests(player, count).Count);
    }
}
