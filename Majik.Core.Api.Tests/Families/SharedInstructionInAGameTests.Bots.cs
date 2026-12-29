using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedInstructionInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotAimsLifeLossAtAnOpponentItCanDefeat(bool client)
    {
        const string name = "Acolyte of Xathrid";
        using var game = new TestGame(carol: new(), dave: new(), seed: 493,
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var acolyte = (Permanent)game.Place(game.Alice, name);
        acolyte.ClearSummoningSickness();
        game.Carol.LoseLife(19);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");
        var bot = Bot(game, client);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(acolyte, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotKeepsItsJarUntilItCanSaveAPermanent(bool client)
    {
        const string name = "Welding Jar";
        using var game = new TestGame(carol: new(), dave: new(), seed: 841,
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var jar = game.Place(game.Alice, name);
        var creature = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Artifact fixture", "{4}", 4, 4).WithType(CardType.Artifact).Build(), game.Alice));
        game.SetTurn(game.Alice);
        var bot = Bot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", creature);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(jar, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.True(creature.IsPresentOnBattlefield);
        Assert.True(creature.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotUsesOpponentDamageAgainstTheWholeTable(bool client)
    {
        const string name = "Bhaal's Invoker";
        using var game = new TestGame(carol: new(), dave: new(), seed: 937,
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var invoker = game.Place(game.Alice, name);
        game.Bob.LoseLife(16);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetPlayer == game.Carol, (_, _) => null));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "8");
        var bot = Bot(game, client);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(invoker, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.True(game.Bob.HasLost);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(16, game.Players[3].LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotKeepsItsLastBlockerWhenAnotherOpponentCanWin(bool client)
    {
        const string name = "Golgari Rotwurm";
        using var game = new TestGame(carol: new(), dave: new(), seed: 385,
            definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        source.Tap();
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Bob, "Grizzly Bears");
        game.Alice.LoseLife(18);
        game.Carol.LoseLife(19);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        var bot = Bot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
