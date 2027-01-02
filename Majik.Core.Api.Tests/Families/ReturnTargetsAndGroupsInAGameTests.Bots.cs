using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ReturnTargetsAndGroupsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsSaveTheirOwnedCreatureAndLeaveItAloneWhenSafe(bool client, int seats)
    {
        using var game = BotTable(client, seats);
        var you = game.Alice;
        var foe = game.Bob;
        var saving = game.Place(you, "Saving Grasp", ZoneType.Hand);
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(foe, "Hill Giant");
        game.AddMana(you, "U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, saving.Zone);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);

        using (game.Game.EnterScope()) bear.ChangeController(foe);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, saving.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseAPaidReturnToSaveAnAlly(bool client, int seats)
    {
        using var game = BotTable(client, seats);
        var you = game.Alice;
        var foe = game.Bob;
        var obelisk = (Permanent)game.Place(you, "Obelisk of Undoing");
        var bear = game.Place(you, "Grizzly Bears");
        var opponent = game.Place(foe, "Hill Giant");
        game.AddMana(you, "CCCCCC");
        await game.ResolveAsync();
        Assert.False(obelisk.IsTapped);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);

        game.SetTurn(foe);
        var murder = game.Place(foe, "Murder", ZoneType.Hand);
        game.AddMana(foe, "CBB");
        Assert.True(await game.CastAsync(foe, murder, bear));
        await game.ResolveAsync();

        Assert.True(obelisk.IsTapped);
        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, murder.Zone);
        Assert.Equal(ZoneType.Battlefield, opponent.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsPayForScapegoatToRescueAnAllyAndLeaveOtherTokens(bool client, int seats)
    {
        using var game = BotTable(client, seats);
        var you = game.Alice;
        var foe = game.Bob;
        var spell = game.Place(you, "Scapegoat", ZoneType.Hand);
        var ally = game.Place(you, "Craw Wurm");
        var payment = (Permanent)game.Place(you, "Memnite");
        payment.MarkAsToken();
        var safe = (Permanent)game.Place(you, "Hill Giant");
        safe.MarkAsToken();
        game.AddMana(you, "W");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, spell.Zone);

        game.SetTurn(foe);
        var murder = game.Place(foe, "Murder", ZoneType.Hand);
        game.AddMana(foe, "CBB");
        Assert.True(await game.CastAsync(foe, murder, ally));
        using (game.Game.EnterScope())
        {
            var ctx = game.Context(you);
            Assert.True(SacrificeSituation.IsDoomed((Permanent)ally));
            Assert.True(ReturnToHandActivationPolicy.Threatened(ctx, you, (Permanent)ally));
            var gain = SacrificeGain.OfSpell(spell, you, game.Players, payment);
            Assert.True(gain > 0, $"The return gains {gain}.");
            var net = CreatureSacrificeActivationPolicy.NetCast(spell, null, null, ctx);
            Assert.True(net > 0, $"The cast gains {net} after its cost.");
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Hand, ally.Zone);
        Assert.False(payment.IsPresentOnBattlefield);
        Assert.True(safe.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldTheRequiredCountWhenMostOfTheTargetsAreTheirOwn(bool client)
    {
        using var game = BotTable(client, 4);
        var you = game.Alice;
        var foe = game.Bob;
        var gale = game.Place(you, "Aether Gale", ZoneType.Hand);
        var allies = Enumerable.Range(0, 5).Select(_ => game.Place(you, "Hill Giant")).ToArray();
        var opponents = new List<Card> { game.Place(foe, "Craw Wurm") };
        game.AddMana(you, "CCCUU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, gale.Zone);

        for (var i = 0; i < 5; i++) opponents.Add(game.Place(foe, "Craw Wurm"));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, gale.Zone);
        Assert.All(allies, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.All(opponents, card => Assert.Equal(ZoneType.Hand, card.Zone));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldASweepUntilItRemovesTheGreaterInvestment(bool client)
    {
        using var game = BotTable(client, 4);
        var you = game.Alice;
        var spell = game.Place(you, "Filter Out", ZoneType.Hand);
        var ally = game.Place(you, "Darksteel Reactor");
        game.Place(game.Bob, "Sol Ring");
        game.AddMana(you, "CUU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, spell.Zone);

        var enemy = (Permanent)game.Place(game.Bob, "Darksteel Forge");
        enemy.MarkAsToken();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Hand, ally.Zone);
        Assert.False(enemy.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsRebukeTheRightSeatAndAvoidAnOpponentsFreeEntry(bool client)
    {
        using var game = BotTable(client, 4);
        var you = game.Alice;
        var foe = game.Bob;
        var other = game.Carol;
        var rebuke = game.Place(you, "River's Rebuke", ZoneType.Hand);
        var value = game.Place(foe, "Elvish Visionary");
        var ally = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "CCCCUU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, rebuke.Zone);

        ((Permanent)game.Place(other, "Hill Giant")).MarkAsToken();
        var target = game.Place(other, "Grizzly Bears");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, rebuke.Zone);
        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(ZoneType.Battlefield, value.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsCastTheUpkeepAuraOnTheOpposingToken(bool client, int seats)
    {
        using var game = BotTable(client, seats);
        var you = game.Alice;
        var foe = game.Bob;
        var mark = (Permanent)game.Place(you, "Mark of Eviction", ZoneType.Hand);
        var ally = game.Place(you, "Craw Wurm");
        var entry = game.Place(foe, "Elvish Visionary");
        game.AddMana(you, "U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, mark.Zone);

        var token = (Permanent)game.Place(foe, "Grizzly Bears");
        token.MarkAsToken();
        await game.ResolveAsync();

        Assert.Same(token, mark.AttachedTo);
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, mark.Zone);
        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(ZoneType.Battlefield, entry.Zone);
        Assert.False(token.IsPresentOnBattlefield);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Quicksilver Geyser", 109)]
    [InlineData("River's Rebuke", 113)]
    [InlineData("Filter Out", 127)]
    public async Task FourBotsFinishASeededGameAfterUsingThePrintedReturn(string name, int seed)
    {
        var seat = new TestSeat(Deck: ["Forest", "Plains", "Island"], Life: 16);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == (name == "Quicksilver Geyser" ? 0 : 1)
                ? BotSeat.Create(player, new BotConfig("Midrange", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var land = 0; land < 6; land++) game.Place(player, "Island");
        }
        ((Permanent)game.Place(game.Bob, "Sol Ring")).MarkAsToken();
        ((Permanent)game.Place(game.Bob, "Craw Wurm")).MarkAsToken();
        ((Permanent)game.Place(game.Bob, "Icy Manipulator")).MarkAsToken();
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "CCCCUU");
        var printed = game.Place(game.Alice, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 25).WaitAsync(HangGuard.Bound);

        Assert.Contains(moves, move => move.Card == printed && move.ToZone == ZoneType.Stack);
        Assert.Contains(moves, move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand);
        Assert.NotNull(result.Winner);
        Assert.Empty(faults.Faults);
    }

    private static TestGame BotTable(bool client, int seats)
    {
        var game = Table(seats);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", 87) : new HeuristicBotAgent());
        return game;
    }
}
