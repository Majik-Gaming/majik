using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Seeded four-seat games exercise both bots' decisions around mill.")]
public sealed partial class MillInstructionInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsMillTheShortestNonemptyOpposingLibrary(bool client)
    {
        const string name = "Ambassador Laquatus";
        using var game = new TestGame(carol: new(), dave: new(), seed: 493, definitions: Definition(name));
        var source = game.Place(game.Alice, name);
        var bot = CreateBot(game.Alice, client, 493);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3");

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        game.Place(game.Alice, "Island", ZoneType.Library);
        var target = game.Carol;
        game.Place(target, "Forest", ZoneType.Library);
        foreach (var other in game.Players.Where(seat => seat != game.Alice && seat != target))
            for (var i = 0; i < 5; i++) game.Place(other, "Swamp", ZoneType.Library);
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        Assert.Same(source, activation.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, activation));
        await game.ResolveAsync();
        Assert.Empty(target.Zones.Library.GetCards());
        Assert.Equal(1, game.Alice.Zones.Library.Count);
        Assert.Equal(5, game.Bob.Zones.Library.Count);
        Assert.False(target.HasLost);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Altar of the Brood", "1", 21)]
    [InlineData("Desperate Bloodseeker", "1B", 35)]
    [InlineData("Merfolk Windrobber", "U", 71)]
    [InlineData("Reito Sentinel", "3", 83)]
    [InlineData("Sphinx Mindbreaker", "5UU", 57)]
    public async Task ASeededGameReachesTheNewMillAbility(string name, string mana, int seed)
    {
        var stock = new TestSeat(Deck: Enumerable.Repeat("Island", 24).ToArray());
        using var game = new TestGame(stock, stock, stock, seed, dave: stock, definitions: Definition(name));
        foreach (var seat in game.Players) game.SetAgent(seat, CreateBot(seat, seat == game.Alice, seed));
        game.SetTurn(game.Alice, Majik.Core.StateMachine.StepStateType.PreCombatMain);
        if (name == "Altar of the Brood")
            await game.EnterAsync(game.Alice, name);
        var card = name == "Altar of the Brood" ? "Ornithopter" : name;
        var added = card == name ? mana : "";
        var events = game.Record<Majik.Core.Events.KeywordActionEvent>();
        await ScenarioKit.Cast(game, game.Alice, card, added);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 110).WaitAsync(HangGuard.Bound);

        Assert.Contains(events, item => item.Action == Majik.Core.Keywords.KeywordActionFamilies.Mill
            && item.Player != game.Alice && item.Objects.Count > 0);
        Assert.DoesNotContain(events, item => item.Action == Majik.Core.Keywords.KeywordActionFamilies.Mill
            && item.Player == game.Alice);
        Assert.Single(game.Players, seat => !seat.HasLost);
    }

    private static IPlayerAgent CreateBot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
