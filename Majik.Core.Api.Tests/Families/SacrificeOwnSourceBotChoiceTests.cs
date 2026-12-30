using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots make of a permanent that is sacrificed for a cast, an entry or a target.</summary>
public sealed class SacrificeOwnSourceBotChoiceTests
{
    /// <summary>A burn spell that kills both takes the bigger creature, not the one that any target removes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BurnTakesTheBiggerOfTheCreaturesItKills(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var fragile = game.Place(game.Bob, "Phantasmal Bear");
        var bigger = game.Place(game.Bob, "Hill Giant");
        game.SetTurn(you);
        game.AddMana(you, "R");
        game.SetAgent(you, Bot(you, client));
        Assert.True(await game.CastAsync(you, game.Place(you, "Flame Slash", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bigger.Zone);
        Assert.Equal(ZoneType.Battlefield, fragile.Zone);
    }

    /// <summary>An Aura with a conditional bonus is scored on its bearer; an opponent's Phantasm dies whatever the bonus is.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConditionalAuraRemovesTheBiggerPhantasm(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var dragon = game.Place(game.Bob, "Phantasmal Dragon");
        var frail = game.Place(game.Bob, "Raging Goblin");
        game.SetTurn(you);
        game.AddMana(you, "R");
        game.SetAgent(you, Bot(you, client));
        Assert.True(await game.CastAsync(you, game.Place(you, "Tahngarth's Rage", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, dragon.Zone);
        Assert.Equal(ZoneType.Battlefield, frail.Zone);
    }

    /// <summary>An ability aimed while the bot's own Aura waits on the stack is judged as that ability.</summary>
    [Fact]
    public async Task AnAbilityAimedInAnswerToAnAuraIsNotTheAura()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var own = game.Place(you, "Hill Giant");
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Tahngarth's Rage", "R", own);
        var pinger = game.Place(you, "Prodigal Pyromancer");
        var context = game.Context(you);
        var ability = Assert.Single(pinger.Abilities.OfType<ActivatedAbility>());
        var request = TargetCollection.PreviewActivation(Assert.Single(ability.TargetRequests), context, you, pinger, null, 0);
        Assert.Null(StaticBearerPolicy.For(context, request));
    }

    /// <summary>The bot gives the Demon up for a spell that is worth as much: a counterspell for a big creature spell, not for a small one.</summary>
    [Theory]
    [InlineData("Colossal Dreadmaw", "4GG", false)]
    [InlineData("Raging Goblin", "R", true)]
    public async Task ACounterspellPaysForTheDemonWhenItStopsAsMuch(string spell, string mana, bool held)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Illusory Demon");
        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, spell, mana);
        Assert.Equal(held, HoldOwnSourceSacrificeCast.HoldsCast(game.Context(game.Alice), counter, null));
    }

    /// <summary>CR 715.3b — the Adventure side is no creature spell, so it doesn't bring in the creature that costs the bot its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotCastsTheAdventureSideBesideTheArmodon(bool client)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), bob: new TestSeat(Deck: ScenarioKit.Library));
        var you = game.Alice;
        var armodon = (Permanent)game.Place(you, "Endangered Armodon");
        var fae = game.Place(you, "Faerie Guidemother", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1W");
        var ctx = game.Context(you);
        Assert.True(HoldOwnSourceSacrificeCast.HoldsCast(ctx, fae, null));
        var ways = CastOptions.Candidates(you, ctx).Where(w => w.Card == fae && w.Alternative is not null).ToList();
        Assert.NotEmpty(ways);
        Assert.All(ways, way => Assert.False(CastJudge.AsAnnounced(ctx, new PriorityAction.CastSpell(fae, [], AlternativeCost: way.Alternative),
            view => HoldOwnSourceSacrificeCast.HoldsCast(view, fae, view.SpellDefinitions?.Invoke(fae, you)))));
        game.SetAgent(you, Bot(you, client));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, armodon.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool client) =>
        client ? Majik.Bot.BotSeat.Create(player, "Default", 5, "heuristic") : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
}
