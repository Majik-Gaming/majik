using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Fact]
    public async Task SoulAttendantOffersOnceForEachCreatureEnteringTogether()
    {
        const string name = "Soul's Attendant";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        game.Place(you, name);
        var life = you.LifeTotal;
        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueYesNo(true);
        var changes = game.Record<LifeChangedEvent>();

        await ScenarioKit.Cast(game, you, "Raise the Alarm", "1W");
        await game.ResolveAsync();

        Assert.Equal(life + 1, you.LifeTotal);
        Assert.Same(you, Assert.Single(changes).Player);
    }

    [Fact]
    public async Task ShepherdCountsItsOwnDeathAndTheLastPowerOfAnotherCreature()
    {
        const string name = "Mycoid Shepherd";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        var shepherd = (Permanent)game.Place(you, name);
        var strong = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        using (game.Game.EnterScope())
        {
            shepherd.Counters.Add(CounterType.MinusOneMinusOne, 1);
            strong.Counters.Add(CounterType.PlusOnePlusOne, 3);
        }
        Assert.Equal(4, shepherd.GetEffectivePower());
        Assert.Equal(5, strong.GetEffectivePower());
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueYesNo(true);
        var changes = game.Record<LifeChangedEvent>();

        await ScenarioKit.Cast(game, you, "Wrath of God", "2WW");
        await game.ResolveAsync();

        Assert.Equal(2, changes.Count);
        Assert.All(changes, life => { Assert.Same(you, life.Player); Assert.Equal(5, life.NewLife - life.PreviousLife); });
        Assert.Equal(ZoneType.Graveyard, shepherd.Zone);
        Assert.Equal(ZoneType.Graveyard, strong.Zone);
    }

    [Fact]
    public async Task AnotherSeatKeepsItsOwnLifeGainRulesAsTheSpellContinues()
    {
        const string name = "Healing Hands";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        var recipient = game.Players.Last();
        await ScenarioKit.PutReplacement(game, you, "Sulfuric Vortex");
        var top = game.Place(you, "Forest", ZoneType.Library);
        var changes = game.Record<LifeChangedEvent>();

        await ScenarioKit.Cast(game, you, name, "2W", recipient);
        await game.ResolveAsync();

        Assert.Empty(changes);
        Assert.Same(top, Assert.Single(you.Zones.Hand.CardsView));
    }

    [Fact]
    public async Task ADepartedTargetNeverReceivesTheGain()
    {
        const string name = "Heroes' Reunion";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var recipient = game.Players.Last();
        var changes = game.Record<LifeChangedEvent>();

        await ScenarioKit.Cast(game, game.Alice, name, "GW", recipient);
        using (game.Game.EnterScope()) game.Game.Leave([recipient], LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.True(recipient.HasLost);
        Assert.Empty(changes);
        Assert.All(game.Players.Take(3), seat => Assert.False(seat.HasLost));
    }

    [Fact]
    public async Task AWaitingLifeOfferCanBeAcceptedInAForkAndDeclinedInTheOriginal()
    {
        const string name = "Soul's Attendant";
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        game.Place(you, name);
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var fork = SandboxGame.From(game.Players, new GameRandom(108), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(true);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);

        var life = you.LifeTotal;
        game.Script(you).QueueYesNo(false);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        await game.ResolveAsync();

        Assert.Equal(life, you.LifeTotal);
        Assert.Equal(life + 1, fork.State.PlayerMap[you].LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChampionKeepsBothProtectionsAndGainsOnlyForOtherCreatures(int seats)
    {
        const string name = "Auriok Champion";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        var other = game.Players.Last();
        var changes = game.Record<LifeChangedEvent>();
        var champion = (Permanent)await game.EnterAsync(you, name);
        await game.ResolveAsync();
        Assert.Empty(changes);

        var black = (Permanent)game.Place(other, "Walking Corpse");
        var red = (Permanent)game.Place(other, "Hill Giant");
        using (game.Game.EnterScope())
        {
            Fx.DealDamageFrom(black, champion, 2);
            Fx.DealDamageFrom(red, champion, 2);
        }
        game.Script(you).QueueYesNo(true);
        await game.EnterAsync(you, "Grizzly Bears");
        await game.ResolveAsync();
        game.Script(you).QueueYesNo(true);
        await game.EnterAsync(other, "Grizzly Bears");
        await game.ResolveAsync();
        await game.EnterAsync(other, "Mind Stone");
        await game.ResolveAsync();

        Assert.True(champion.IsPresentOnBattlefield);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.Same(you, change.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClawChecksSpellColorForEitherCasterAndOnlyOnTheBattlefield(int seats)
    {
        const string name = "Dragon's Claw";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: ReadCard(name));
        var you = game.Alice;
        var other = game.Players.Last();
        var source = game.Place(you, name);
        var changes = game.Record<LifeChangedEvent>();

        await CastCreature(you, "{R}", "R", accept: true);
        await CastCreature(other, "{U}", "U", accept: false);
        await CastCreature(other, "{R}{W}", "RW", accept: true);
        game.Leave(source, ZoneType.Graveyard);
        await CastCreature(you, "{R}", "R", accept: false);

        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.Same(you, change.Player));

        async Task CastCreature(Majik.Core.Players.Player caster, string cost, string mana, bool accept)
        {
            var spell = CardDefinition.Creature("Color fixture", cost, 1, 1).Build();
            var card = game.Place(caster, DefinitionBuild.Build(spell, caster), ZoneType.Hand);
            game.SetTurn(caster);
            if (accept) game.Script(you).QueueYesNo(true);
            game.AddMana(caster, mana);
            Assert.True(await game.CastAsync(caster, card));
            await game.ResolveAsync();
        }
    }
}
