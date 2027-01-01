using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsCastSigilOnTheirOwnDealer(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var you = game.Alice;
        var attacker = new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        attacker.ClearSummoningSickness();
        var other = new WatchedCreatureFixtures.Creature(Power: 2).Place(game, you);
        other.ClearSummoningSickness();
        var foe = new WatchedCreatureFixtures.Creature(Power: 6).Place(game, game.Bob);
        var aura = game.Place(you, Printed(game, you, "Sigil of Sleep"), ZoneType.Hand);
        game.AddMana(you, "{U}");
        game.SetTurn(you);
        var bot = DamageBot(game, engineBot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(aura, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Same(attacker, ((Permanent)aura).AttachedTo);

        DamageFunnel.Deal(game.Bob, 1, attacker);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, foe.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsHoldAnActivationThatCanOnlyDealPreventedDamage(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var you = game.Alice;
        var dragon = Ready(game, you, "Niv-Mizzet, Dracogenius");
        new WatchedCreatureFixtures.Creature(Toughness: 5).Place(game, game.Bob);
        new WatchedCreatureFixtures.Creature().Place(game, you);
        foreach (var player in game.Players)
            game.Place(player, "Forest", ZoneType.Library);
        game.AddMana(you, "{U}{R}");
        game.SetTurn(you, StepStateType.PreCombatMain);
        var bot = DamageBot(game, engineBot);
        var prevention = new LambdaReplacement<DamageIntent>((hit, _) => hit.Source == dragon, (_, _) => null);
        game.Services.Replacements.Register(prevention);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Services.Replacements.Unregister(prevention);

        var hand = you.Zones.Hand.Count;
        var ping = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(dragon, ping.Ability.Source);
        Assert.True(await game.ActAsync(you, ping));
        await game.ResolveAsync();
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
        Assert.Contains(game.Players.Where(player => player != you), player => player.LifeTotal == 19);
    }

    private static IPlayerAgent DamageBot(TestGame game, bool engineBot)
    {
        IPlayerAgent bot = engineBot ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
