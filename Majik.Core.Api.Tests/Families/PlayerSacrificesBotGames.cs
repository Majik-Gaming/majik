using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Sacrifices ... of their choice" as both bots play it, in seeded games at two and four seats (CR 701.21a): what
/// an edict takes is what each opponent can best spare, so a token stops one, and "each player" counts the bot's own
/// loss. A bot that is asked gives up what it can best spare.
/// </summary>
public sealed class PlayerSacrificesBotGames
{
    private const int Seed = 617;

    public static TheoryData<int, bool> Tables() => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    /// <param name="theirs">What every opponent has: "creature" or "creature,token".</param>
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task ABotUsesAnEdictWhenItTakesSomethingWorthTheCard(
        string card, string theirs, int mine, bool casts, int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var bot = Bot(you, shipped, 0);
        game.SetAgent(you, bot);
        game.SetTurn(you);
        for (var i = 0; i < 5; i++) game.Place(you, "Swamp");
        for (var i = 0; i < mine; i++) game.Place(you, "Colossal Dreadmaw");
        foreach (var opponent in game.Players.Where(player => player != you))
            foreach (var kind in theirs.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (kind == "token") Token(game, opponent);
                else game.Place(opponent, "Colossal Dreadmaw");
        var held = game.Place(you, card, ZoneType.Hand);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));

        Assert.Equal(casts, action is PriorityAction.CastSpell cast && cast.Card == held);
    }

    public static TheoryData<string, string, int, bool, int, bool> Boards()
    {
        var boards = new TheoryData<string, string, int, bool, int, bool>();
        foreach (var (seats, shipped) in new[] { (2, false), (2, true), (4, false), (4, true) })
        {
            // One good creature invites the edict; a token stands in front of it.
            boards.Add("Cruel Edict", "creature", 0, true, seats, shipped);
            boards.Add("Cruel Edict", "creature,token", 0, false, seats, shipped);
            boards.Add("Cruel Edict", "", 0, false, seats, shipped);
            boards.Add("Barter in Blood", "creature", 0, true, seats, shipped);
            boards.Add("Barter in Blood", "", 2, false, seats, shipped);
            boards.Add("Fleshbag Marauder", "creature", 0, true, seats, shipped);
            boards.Add("Fleshbag Marauder", "", 2, false, seats, shipped);
        }

        return boards;
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotThatMustSacrificeGivesUpTheTokenAndKeepsItsBestCreature(int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            if (player != you) game.SetAgent(player, Bot(player, shipped, i));
        }

        var best = (Permanent)game.Place(foe, "Colossal Dreadmaw");
        var token = Token(game, foe);
        var spell = game.Place(you, "Innocent Blood", ZoneType.Hand);
        game.AddMana(you, "B");
        using var faults = EngineDiagnostics.Collect();

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, best.Zone);
        Assert.NotEqual(ZoneType.Battlefield, token.Zone);
        Assert.Empty(faults.Faults);
    }

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, seed: Seed, playersGame: true);
    }

    private static IPlayerAgent Bot(Player player, bool shipped, int index) => shipped
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: Seed + index))
        : new HeuristicBotAgent();

    private static Permanent Token(TestGame game, Player owner)
    {
        var model = (Permanent)game.Place(owner, "Memnite", ZoneType.Exile);
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(model, owner, 1, game.Services.Zones)[0];
    }
}
