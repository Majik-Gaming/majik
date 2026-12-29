using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ReunionCanNameItsCasterOrAnotherSeat(int seats, bool self)
    {
        const string name = "Heroes' Reunion";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var recipient = self ? game.Alice : game.Players.Last();
        var before = game.Players.Select(seat => seat.LifeTotal).ToArray();
        var watchers = game.Players.ToDictionary(seat => seat,
            seat => (Permanent)game.Place(seat, "Ajani's Pridemate"));
        var changes = game.Record<LifeChangedEvent>();
        await ScenarioKit.Cast(game, game.Alice, name, "GW", recipient);

        var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(game.Players, targets.LegalCandidates.Cast<Majik.Core.Players.Player>());
        await game.ResolveAsync();

        Assert.Same(recipient, Assert.Single(changes).Player);
        foreach (var (seat, watcher) in watchers)
            Assert.Equal(seat == recipient ? 1 : 0, watcher.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(game.Players.Select((seat, i) => before[i] + (seat == recipient ? 7 : 0)),
            game.Players.Select(seat => seat.LifeTotal));
    }

    [Theory]
    [InlineData(0, -7)]
    [InlineData(1, -14)]
    public async Task TheNamedPlayerChoosesHowToApplyTwoReplacements(int choice, int delta)
    {
        const string name = "Heroes' Reunion";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var recipient = game.Players.Last();
        game.Place(game.Bob, "Tainted Remedy");
        game.Place(recipient, "Boon Reflection");
        var asked = 0;
        game.Services.Replacements.OrderChooser = (seat, options) =>
        {
            Assert.Same(recipient, seat);
            Assert.Equal(2, options.Count);
            asked++;
            return choice;
        };
        var life = recipient.LifeTotal;
        var changes = game.Record<LifeChangedEvent>();

        await ScenarioKit.Cast(game, game.Alice, name, "GW", recipient);
        await game.ResolveAsync();

        Assert.Equal(1, asked);
        Assert.Equal(life + delta, recipient.LifeTotal);
        Assert.Same(recipient, Assert.Single(changes).Player);
    }

    [Fact]
    public async Task ATargetThatBecomesIllegalDoesNotGainLife()
    {
        const string name = "Heroes' Reunion";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var recipient = game.Players.Last();
        var changes = game.Record<LifeChangedEvent>();
        var spell = await ScenarioKit.Cast(game, game.Alice, name, "GW", recipient);
        game.Place(recipient, "Leyline of Sanctity");

        await game.ResolveAsync();

        Assert.Empty(changes);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task PeacemakerChangesEveryoneStillPlayingBeforeAnnouncingAGain(int seats, bool someoneLeft)
    {
        const string name = "Centaur Peacemaker";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var recipient = game.Players.Last();
        game.Place(recipient, "Boon Reflection");
        var departed = someoneLeft ? game.Players[2] : null;
        if (departed is not null)
            using (game.Game.EnterScope()) game.Game.Leave([departed], LeaveReason.Conceded);
        game.SetTurn(game.Bob);
        var before = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
        var changes = game.Record<LifeChangedEvent>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ =>
        {
            foreach (var seat in game.Players)
                Assert.Equal(before[seat] + (seat == departed ? 0 : seat == recipient ? 8 : 4), seat.LifeTotal);
        });

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal(game.Players.Skip(1).Append(game.Alice).Where(seat => seat != departed), changes.Select(change => change.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeathcurseOgreCanMakeTwoPlayersLoseAtOnce(int seats)
    {
        const string name = "Deathcurse Ogre";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var source = (Permanent)game.Place(game.Alice, name);
        game.Alice.LifeTotal = game.Bob.LifeTotal = 3;
        var changes = game.Record<LifeChangedEvent>();

        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();

        Assert.Equal(seats, changes.Count);
        Assert.True(game.Alice.HasLost);
        Assert.True(game.Bob.HasLost);
        Assert.Single(game.Game.Departures.Select(departure => departure.Order).Distinct());
        Assert.Null(game.Game.Standing.Winner);
        Assert.Single(game.Game.Standing.Rows.Where(row => row.Player == game.Alice || row.Player == game.Bob)
            .Select(row => row.Place).Distinct());
        Assert.All(game.Players.Skip(2), seat => { Assert.False(seat.HasLost); Assert.Equal(17, seat.LifeTotal); });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SteamBeastOmitsItsControllerFromTheTargetOffer(int seats)
    {
        const string name = "Soldevi Steam Beast";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var source = (Permanent)game.Place(game.Alice, name);
        var recipient = game.Players.Last();
        game.Script(game.Alice).QueueTargets([recipient]);
        using (game.Game.EnterScope()) Assert.True(Fx.Tap(source, game.Alice));
        source.ChangeController(recipient);
        var changes = game.Record<LifeChangedEvent>();

        await game.ResolveAsync();

        Assert.Equal(seats - 1, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates.Count);
        Assert.DoesNotContain(game.Alice, game.Script(game.Alice).TargetRequestsSeen[0].LegalCandidates);
        Assert.Same(recipient, Assert.Single(changes).Player);
    }

    [Theory]
    [InlineData("At the beginning of your upkeep, gain 1 life.")]
    [InlineData("At the beginning of your upkeep, you may gain 1 life for each artifact.")]
    [InlineData("At the beginning of your upkeep, you may you gain 1 life.")]
    [InlineData("When this creature enters, each player gains 4 life unless they pay {1}.")]
    [InlineData("When this creature enters, each player loses 3 life at random.")]
    public void UnreadWordingDoesNotBecomeAnInstruction(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, null, out _));
}
