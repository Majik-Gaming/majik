using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class SbaChoicesInAGameTests
{
    private const string Legend = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheActiveSeatFinishesItsChoicesBeforeTheNextSeatAnswers(int seats, bool takeCommander)
    {
        using var game = Table(seats);
        Permanent? battle = null;
        if (seats == 4)
        {
            game.Script(game.Bob).QueueChoice(_ => [game.Alice]);
            battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan");
            battle.BattleProtectorId = game.Bob.Id;
        }

        var arrival = game.CommandersOf(game.Alice).Single();
        game.Services.Zones.MoveCard(arrival, ZoneType.Command, ZoneType.Exile);
        var keep = (Permanent)game.Place(game.Bob, Legend);
        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, keep);

        var activeChoices = new List<string>();
        if (battle is not null)
            game.Script(game.Bob).QueueChoice(_ =>
            {
                game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
                activeChoices.Add("battle");
                return [game.Carol];
            });
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            game.Script(game.Alice).YesNoAsked.Should().BeEmpty("Bob is active and Alice is nonactive");
            candidates.Should().BeEquivalentTo(new[] { keep, copy });
            arrival.Zone.Should().Be(ZoneType.Exile);
            if (battle is not null) battle.BattleProtectorId.Should().Be(game.Bob.Id);
            activeChoices.Add("legend");
            return [keep];
        });
        game.Script(game.Alice).QueueYesNo(takeCommander);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        activeChoices.Should().Equal(seats == 4 ? ["battle", "legend"] : new[] { "legend" });
        game.Script(game.Alice).YesNoAsked.Should().Equal(CommandZoneReturn.QuestionFrom(Legend, ZoneType.Exile));
        keep.Zone.Should().Be(ZoneType.Battlefield);
        copy.Zone.Should().Be(ZoneType.Graveyard);
        arrival.Zone.Should().Be(takeCommander ? ZoneType.Command : ZoneType.Exile);
        if (battle is not null) battle.BattleProtectorId.Should().Be(game.Carol.Id);
        if (takeCommander)
        {
            var copyMove = moves.Single(move => move.Card == copy);
            copyMove.Simultaneous.Should().NotBeNull();
            moves.Single(move => move.Card == arrival).Simultaneous.Should().Be(copyMove.Simultaneous);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenCommanderDiesBeforeItsOwnerIsAskedInTheNextCheck(int seats)
    {
        using var game = Table(seats);
        var commander = (Permanent)await game.EnterAsync(game.Alice, game.CommandersOf(game.Alice).Single());
        game.Services.Effects.Register(ControlEffects.Gain(commander, game.Bob));
        var keep = game.Place(game.Bob, Legend);
        Fx.DealDamage(commander, 2);
        Fx.DealDamage((Permanent)game.Place(game.Alice, "Grizzly Bears"), 2);
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            candidates.Should().Contain(commander);
            commander.Zone.Should().Be(ZoneType.Battlefield);
            game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
            return [keep];
        });
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        var departures = moves.Where(move => move.Card == commander).ToArray();
        departures.Select(move => move.ToZone).Should().Equal(ZoneType.Graveyard, ZoneType.Command);
        departures[0].LkiController.Should().Be(game.Bob);
        departures[0].Simultaneous.Should().NotBeNull();
        departures[1].Simultaneous.Should().BeNull();
        game.Script(game.Alice).YesNoAsked.Should().Equal(CommandZoneReturn.QuestionFrom(Legend, ZoneType.Graveyard));
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task OneSeatChoosesProtectorsByBattleTimestamp()
    {
        using var game = Table(4);
        game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
        var older = (Permanent)await game.EnterAsync(game.Alice, "Invasion of Gobakhan");
        game.Script(game.Bob).QueueChoice(_ => [game.Alice]);
        var newer = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan");
        game.Services.Effects.Register(ControlEffects.Gain(older, game.Bob));
        older.BattleProtectorId = game.Bob.Id;
        newer.BattleProtectorId = game.Bob.Id;
        game.Bob.Zones.Battlefield.CardsView.Should().Equal(newer, older);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        game.Script(game.Bob).QueueChoice(_ => [game.Players[3]]);

        await game.ResolveAsync();

        older.BattleProtectorId.Should().Be(game.Carol.Id);
        newer.BattleProtectorId.Should().Be(game.Players[3].Id);
    }

    [Fact]
    public async Task AProtectorAnswerThatNamesTheConcedingSeatIsDiscarded()
    {
        using var game = Table(4);
        game.Script(game.Bob).QueueChoice(_ => [game.Alice]);
        var battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan");
        battle.BattleProtectorId = game.Bob.Id;
        var commander = game.CommandersOf(game.Alice).Single();
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Exile);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        game.Script(game.Bob).QueueChoice(options =>
        {
            options.Should().NotContain(game.Carol);
            return [game.Players[3]];
        });
        game.Script(game.Alice).QueueYesNo(true);
        Task? conceded = null;
        var protectors = new List<object?>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision.For == game.Bob) protectors.Add(answer.Answer);
            else if (answer.Decision is YesNo) conceded = game.Game.ConcedeWhenNextChecked(game.Carol);
        };

        await game.ResolveAsync();

        conceded.Should().NotBeNull();
        await conceded!;
        protectors.Should().ContainInOrder(game.Carol, game.Players[3]);
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        battle.BattleProtectorId.Should().Be(game.Players[3].Id);
        commander.Zone.Should().Be(ZoneType.Command);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotsUseTheirExistingAnswersInTurnOrder(int seats)
    {
        using var game = Table(seats, seed: 109);
        foreach (var player in game.Players) game.SetAgent(player, new HeuristicBotAgent());
        var arrival = game.CommandersOf(game.Alice).Single();
        game.Services.Zones.MoveCard(arrival, ZoneType.Command, ZoneType.Exile);
        var older = game.Place(game.Bob, Legend);
        var younger = game.Place(game.Bob, Legend);
        var log = new DecisionLog();
        log.Attach(game.Game);

        await game.ResolveAsync();

        var choices = log.Entries.Where(e => e.Decision is DeclarativeChoice or YesNo).ToArray();
        choices.Select(e => e.Decision.For).Should().Equal(game.Bob, game.Alice);
        older.Zone.Should().Be(ZoneType.Battlefield);
        younger.Zone.Should().Be(ZoneType.Graveyard);
        arrival.Zone.Should().Be(ZoneType.Command);
    }

    private static TestGame Table(int seats, int seed = 1)
    {
        var extra = seats == 4 ? new TestSeat(Commanders: ["Thalia, Guardian of Thraben"]) : null;
        var game = new TestGame(new TestSeat(Commanders: [Legend]),
            new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]), extra, seed: seed, format: GameFormat.Commander, dave: extra);
        game.SetTurn(game.Bob);
        return game;
    }
}
