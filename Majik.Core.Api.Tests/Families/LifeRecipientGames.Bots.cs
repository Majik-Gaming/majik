using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeTheFreeGainAndDeclineTheReplacedLoss(bool client)
    {
        const string name = "Ajani's Mantra";
        using var game = new TestGame(carol: new(), dave: new(), definitions: ReadCard(name));
        var you = game.Alice;
        game.Place(you, name);
        game.SetAgent(you, Bot(you, client, 17));
        game.SetTurn(you);
        var life = you.LifeTotal;

        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(life + 1, you.LifeTotal);
        game.Place(game.Bob, "Tainted Remedy");
        game.SetTurn(you, turn: 2);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(life + 1, you.LifeTotal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsAimAGainAtThemselvesOrAnOpponentItHurts(bool client, bool remedy)
    {
        const string name = "Heroes' Reunion";
        using var game = new TestGame(carol: new(), dave: new(), definitions: ReadCard(name));
        var you = game.Alice;
        var foe = game.Players.Last();
        var spell = game.Place(you, name, ZoneType.Hand);
        if (remedy) game.Place(you, "Tainted Remedy");
        you.LifeTotal = remedy ? 15 : 8;
        foe.LifeTotal = 10;
        game.SetTurn(you);
        game.AddMana(you, "GW");
        var bot = Bot(you, client, 18);
        game.SetAgent(you, bot);
        var context = game.Context(you);
        var definition = context.SpellDefinitions!(spell, you)!;
        var request = Assert.Single(definition.TargetRequests) with
        {
            LegalCandidates = [.. game.Players],
            Effect = definition.Effect,
        };
        Assert.Same(remedy ? foe : you, Assert.Single(await bot.ChooseTargetsAsync(context, request)));

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();
        Assert.Equal(15, you.LifeTotal);
        Assert.Equal(remedy ? 3 : 10, foe.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldTheirOwnLethalLossAndCastWhenOnlyAnOpponentDies(bool client)
    {
        const string name = "Howling Banshee";
        using var game = new TestGame(carol: new(), dave: new(), definitions: ReadCard(name));
        var you = game.Alice;
        var foe = game.Players.Last();
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        for (var i = 0; i < 4; i++) game.Place(you, "Swamp");
        game.AddMana(you, "2BB");
        var bot = Bot(you, client, 19);
        game.SetAgent(you, bot);
        you.LifeTotal = foe.LifeTotal = 3;

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        you.LifeTotal = 5;
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        Assert.Equal(2, you.LifeTotal);
        Assert.True(foe.HasLost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepManaForACreatureInsteadOfBuyingOneLifeAtTwenty(bool client)
    {
        const string name = "Orzhov Guildmage";
        using var game = new TestGame(carol: new(), dave: new(), definitions: ReadCard(name));
        var you = game.Alice;
        game.Place(you, name);
        var creature = game.Place(you, "Savannah Lions", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(you, "Plains");
        game.SetTurn(you);
        game.AddMana(you, "2W");
        var bot = Bot(you, client, 23);
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(creature, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        game.SetTurn(you, turn: 2);
        game.AddMana(you, "2W");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) =>
        client ? BotSeat.Create(player, "Default", seed, "heuristic") : new HeuristicBotAgent();
}
