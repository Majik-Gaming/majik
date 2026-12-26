using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayerDrawTriggerRulesTests
{
    // CR 702.52a, 614.6: the dredged card is returned, not drawn. It has no number, and the draws after it have the next ones.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADredgedDraw_IsNoDrawAndHasNoNumber(int seats)
    {
        using var game = New(seats);
        var every = Listener(game, game.Alice, Draws);
        var second = Listener(game, game.Alice, Second);
        var third = Listener(game, game.Alice, "Whenever you draw your third card each turn");
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueYesNo(true);
        game.PushSpell(game.Alice, new Sorcery("Draw probe", "{0}"),
            Effect.WithContext("Draw three", static async ctx => await Fx.DrawCardsAsync(ctx.Controller, 3, ctx)));
        await game.ResolveAsync();

        imp.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(3, "the dredged card and two drawn ones");
        Counters(every).Should().Be(2);
        Counters(second).Should().Be(1);
        Counters(third).Should().Be(0);
    }

    // CR 121.5: a card put into a hand is not drawn.
    [Fact]
    public async Task ACardPutIntoTheHand_IsNoDraw()
    {
        using var game = New(2);
        var every = Listener(game, game.Alice, Draws);
        var second = Listener(game, game.Alice, Second);
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(game.Alice.Zones.Library.GetCards().First(), ZoneType.Library, ZoneType.Hand);
        await game.ResolveAsync();
        Counters(second).Should().Be(0);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();

        Counters(every).Should().Be(2);
        Counters(second).Should().Be(1);
    }

    // CR 603.2: at three and more seats each opponent has a count, and all of them start again with every player's turn.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EachOpponentsCount_IsItsOwn_InEveryTurn(int seats)
    {
        using var game = New(seats);
        var theirs = Listener(game, game.Alice, TheirSecond);
        var seen = new List<(int Turn, int Counters)>();
        var foes = game.Players.Where(player => player != game.Alice).ToList();
        // Alice's own turn: nobody but her draws twice. In each opponent's turn that opponent alone does.
        foreach (var active in game.Players)
        {
            // The active player has drawn for the turn: one draw more is its second, and every other's first.
            game.Script(active).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                foreach (var player in game.Players) Draw(game, player, 1);
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(active, turn: 2 + seen.Count);
            seen.Add((seen.Count, Counters(theirs)));
        }

        seen.Select(turn => turn.Counters).Should().Equal(Enumerable.Range(0, seats));

        // Two opponents' second cards in one turn are two triggers, a third card none.
        game.SetTurn(game.Alice, turn: 20);
        foreach (var player in game.Players) player.ResetTurnTrackers();
        foreach (var foe in foes) Draw(game, foe, 1);
        Draw(game, foes[0], 2);
        Draw(game, foes[1], 1);
        await game.ResolveAsync();
        Counters(theirs).Should().Be(seats - 1 + 2);
    }

    // CR 101.4, 603.3b: watchers of all four seats go on the stack from the active player on, and resolve the other way.
    [Fact]
    public async Task WatchersOfEverySeat_AreOrderedFromTheActivePlayer()
    {
        using var game = New();
        foreach (var player in game.Players) Listener(game, player, Anyones, "you gain 1 life");
        game.SetTurn(game.Carol);
        Draw(game, game.Bob, 1);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Carol);

        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(ability => ability.Controller)
            .Should().Equal(game.Carol, game.Players[3], game.Alice, game.Bob);
        await game.ResolveAsync();
        game.Players.Should().OnlyContain(player => player.LifeTotal == 21);
    }

    // CR 704.5a, 800.4a: a draw of seven kills its drawer (or the drawer's opponents) before all seven triggers resolved.
    [Theory]
    [InlineData("Underworld Dreams", 2)]
    [InlineData("Underworld Dreams", 4)]
    [InlineData("Psychosis Crawler", 2)]
    [InlineData("Psychosis Crawler", 4)]
    public async Task ADrawOfSeven_ThatKillsPartWay_Ends(string card, int seats)
    {
        using var faults = Majik.Core.Game.EngineDiagnostics.Collect();
        using var game = New(seats);
        for (var i = 0; i < 7; i++)
            foreach (var player in game.Players)
                game.Place(player, "Island", ZoneType.Library);
        game.Place(game.Alice, card);
        var dreams = card == "Underworld Dreams";
        var drawer = dreams ? game.Bob : game.Alice;
        using (game.Game.EnterScope()) Fx.LoseLife(game.Bob, 17);
        game.SetTurn(game.Alice);
        Draw(game, drawer, 7);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        game.Bob.HasLost.Should().BeTrue();
        game.Alice.HasLost.Should().BeFalse();
        if (seats == 4)
        {
            game.Players.Where(player => player != game.Alice && player != game.Bob).Select(player => player.LifeTotal)
                .Should().OnlyContain(life => life == (dreams ? 20 : 13), "the triggers that were left still resolve");
            game.Services.Stack.Count.Should().Be(0);
        }

        faults.Faults.Should().BeEmpty();
    }

    // Every pool line whose event is a player's draw: what the product claims is that event with a row that does not make
    // it again (CR 121.2), and the near misses of the heads are claimed by nobody.
    [Fact]
    public void ThePoolsDrawLines_AreClaimedAsDrawsOrNotAtAll()
    {
        List<string> claimed = [], repeating = [];
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        foreach (var line in PrintedLines.Of(card))
        {
            if (!line.Text.Contains("draw", StringComparison.Ordinal)
                || Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line.Text, card, out _) is not { When: TriggerDef.PlayerDraws when } frame)
                continue;
            if (TriggeredLineFamily.ProofOf(frame) is null) continue;
            claimed.Add(card.Name);
            if (TriggerProduct.EventOf(when)!.Repeats(when, frame.Effect)) repeating.Add(card.Name);
        }

        repeating.Should().BeEmpty();
        claimed.Should().Contain(["Underworld Dreams", "Psychosis Crawler", "Thopter Fabricator", "Mind's Eye"])
            .And.NotContain(["Consecrated Sphinx", "Orcish Bowmasters"]);
    }

    // CR 704.5b: a bot does not draw from an empty library for its own payoff, nor aim the damage at itself.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    [InlineData(1, 20)]
    [InlineData(2, 20)]
    public async Task ABotWithNivMizzet_NeitherDecksNorShootsItself(int seed, int library)
    {
        using var game = New(2);
        game.Place(game.Alice, "Niv-Mizzet, the Firemind");
        using (game.Game.EnterScope())
        {
            foreach (var card in game.Alice.Zones.Library.GetCards().Skip(library).ToArray())
                game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile);
        }

        while (game.Alice.Zones.Library.Count < library) game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "boros-energy", seed: seed));
        var aliceLost = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Events.LifeChangedEvent>(e =>
        {
            if (e.Player == game.Alice && e.NewLife < e.PreviousLife) aliceLost++;
        });

        var drawn = game.Record<Majik.Core.Events.CardDrawnEvent>();

        // Two turns of hers: the ability draws in each while a card is left, beside the second turn's draw step.
        await game.PlayOnAsync(game.Alice, 3, 5).WaitAsync(HangGuard.Bound);

        drawn.Count(e => e.Player == game.Alice).Should().Be(Math.Min(library, 3));
        game.Alice.TriedToDrawFromEmptyLibrary.Should().BeFalse();
        aliceLost.Should().Be(0);
    }

    // CR 603.5, 704.5b: the chain of Niv-Mizzet and Curiosity ends when a bot says so. With fewer cards than its opponent
    // has life, drawing on would lose the game.
    [Theory]
    [InlineData(5, 20)]
    [InlineData(30, 6)]
    public async Task ABotStopsAChainOfItsOwnDraws_BeforeItsLibraryIsEmpty(int library, int life)
    {
        using var game = New(2);
        var niv = (Permanent)game.Place(game.Alice, "Niv-Mizzet, the Firemind");
        var curiosity = (Permanent)game.Place(game.Alice, "Curiosity");
        using (game.Game.EnterScope())
        {
            curiosity.AttachTo(niv);
            foreach (var card in game.Alice.Zones.Library.GetCards().ToArray())
                game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile);
            Fx.LoseLife(game.Bob, 20 - life);
        }

        for (var i = 0; i < library; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "boros-energy", seed: 1));
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.TriedToDrawFromEmptyLibrary.Should().BeFalse();
        game.Bob.LifeTotal.Should().BeLessThan(life);
    }
}
