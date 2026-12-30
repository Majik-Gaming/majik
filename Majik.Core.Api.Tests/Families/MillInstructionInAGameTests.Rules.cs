using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MillInstructionInAGameTests
{
    private static Dictionary<string, CardDefinition> Definition(string name)
    {
        var reading = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(reading.Card is not null, string.Join("; ", reading.Refusals));
        return new() { [name] = reading.Card!.Definition };
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AmbassadorMillsWhatRemainsAndThePlayerLosesOnTheirNextDraw(int seats)
    {
        const string name = "Ambassador Laquatus";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: Definition(name));
        var target = game.Players.Last();
        var last = game.Place(target, "Island", ZoneType.Library);
        var source = game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), target));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, last.Zone);
        Assert.False(target.HasLost);

        game.Place(game.Alice, "Mountain", ZoneType.Library);
        await game.RunTurnAsync(target);
        Assert.True(target.HasLost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ErasureChoosesItsTargetBeforeAskingItsControllerToMill(bool accepts)
    {
        const string name = "Jace's Erasure";
        using var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        game.Place(game.Alice, name);
        var target = game.Carol;
        var top = game.Place(target, "Island", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(accepts);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Alice, 1);
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.True(game.Players.ToHashSet().SetEquals(request.LegalCandidates.OfType<Majik.Core.Players.Player>()));
        Assert.Same(game.Alice, Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<YesNo>()).For);
        Assert.Equal(accepts ? ZoneType.Graveyard : ZoneType.Library, top.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATriggeredMillNamesItsTargetBeforeOfferingPayment(bool accepts)
    {
        const string text = "Whenever a player casts a blue spell, you may pay {1}. If you do, target player mills two cards.";
        var fixture = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text };
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, fixture, out _);
        Assert.NotNull(frame);

        using var game = new TestGame(carol: new());
        var source = CardDefinition.Creature(fixture.Name, "", 2, 2).WithAbility(frame).Build();
        game.Place(game.Alice, DefinitionBuild.Build(source, game.Alice));
        var target = game.Carol;
        var (first, second) = StockVictim(game, target);
        game.AddMana(game.Alice, "C");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(accepts);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "U");
        var spell = game.Place(game.Bob, "Merfolk of the Pearl Trident", ZoneType.Hand);

        Assert.True(await game.CastAsync(game.Bob, spell));
        await game.ResolveAsync();

        var decisions = log.Entries.Select(entry => entry.Decision).ToList();
        var choice = Assert.Single(decisions.OfType<ChooseTargets>());
        var payment = Assert.Single(decisions.OfType<YesNo>(), decision => decision.Offer is not null);
        Assert.True(decisions.IndexOf(choice) < decisions.IndexOf(payment));
        Assert.Same(game.Alice, payment.For);
        Assert.Equal(accepts ? ZoneType.Graveyard : ZoneType.Library, first.Zone);
        Assert.Equal(first.Zone, second.Zone);
    }

    [Fact]
    public async Task AnOptionalSelfMillIsUnavailableWithTooFewCards()
    {
        const string name = "Circle of the Land Druid";
        using var game = new TestGame(definitions: Definition(name));
        var last = game.Place(game.Alice, "Forest", ZoneType.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueYesNo(true);

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.DoesNotContain(log.Entries, entry => entry.Decision is YesNo);
        Assert.Equal(ZoneType.Library, last.Zone);
    }

    [Theory]
    [InlineData(0, ZoneType.Exile)]
    [InlineData(1, ZoneType.Hand)]
    public async Task TheMillingPlayerOrdersReplacementsAndOnlyTheChosenOneIsSpent(int order, ZoneType destination)
    {
        const string name = "Desperate Bloodseeker";
        using var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        var player = game.Carol;
        var top = game.Place(player, "Forest", ZoneType.Library);
        LambdaReplacement<ZoneMoveIntent> Instead(ZoneType zone) => new(
            (move, _) => move.Card == top && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = zone }, oneShot: true, tag: zone.ToString());
        var exile = Instead(ZoneType.Exile);
        var hand = Instead(ZoneType.Hand);
        game.Services.Replacements.Register(exile);
        game.Services.Replacements.Register(hand);
        game.Script(game.Alice).QueueTargets([player]);
        game.Script(player).QueueReplacementOrder(order);
        var mills = game.Record<KeywordActionEvent>();

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal(destination, top.Zone);
        Assert.Single(game.Script(player).ReplacementOrdersAsked);
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
        var remaining = game.Services.Replacements.Registered<ZoneMoveIntent>();
        Assert.Contains(order == 0 ? hand : exile, remaining);
        Assert.DoesNotContain(order == 0 ? exile : hand, remaining);
        // CR 701.17c: the card exiled instead is still found, the one sent to a hand is not.
        Assert.Equal(destination == ZoneType.Exile ? [top] : [], Assert.Single(mills).Objects);
    }

    [Fact]
    public async Task AltarMillsTheRemainingOpponentsTogetherAndRecordsTheActualCards()
    {
        const string name = "Altar of the Brood";
        using var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        game.Place(game.Alice, name);
        var yours = game.Place(game.Alice, "Mountain", ZoneType.Library);
        var replaced = game.Place(game.Bob, "Island", ZoneType.Library);
        var departing = game.Carol;
        var surviving = game.Players.Last();
        var milled = game.Place(surviving, "Forest", ZoneType.Library);
        game.Place(departing, "Swamp", ZoneType.Library);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.Card == replaced && intent.ToZone == ZoneType.Graveyard,
            (intent, _) => intent with { ToZone = ZoneType.Exile }));
        var moves = game.Record<CardsMovedTogetherEvent>();
        var events = game.Record<KeywordActionEvent>();
        await game.EnterAsync(game.Alice, "Ornithopter");
        departing.LoseLife(20);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.True(departing.HasLost);
        Assert.Equal(ZoneType.Library, yours.Zone);
        Assert.Equal(ZoneType.Exile, replaced.Zone);
        Assert.Equal(ZoneType.Graveyard, milled.Zone);
        var together = Assert.Single(moves, batch => batch.Moves.Moves.Any(move => move.Card == milled));
        Assert.Contains(together.Moves.Moves, move => move.Card == replaced);
        var mills = events.Where(item => item.Action == Majik.Core.Keywords.KeywordActionFamilies.Mill).ToArray();
        Assert.Equal(new[] { game.Bob, surviving }, mills.Select(item => item.Player));
        Assert.Same(replaced, Assert.Single(mills[0].Objects));
        Assert.Same(milled, Assert.Single(mills[1].Objects));
    }
}
