using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedNextCastCopyInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsArmOneCopyForAnAffordableSpellFromTheirOwnHand(bool clientBot)
    {
        using var game = Table(4);
        var you = game.Alice;
        var post = Install(game, 6);
        var otherPost = Install(game, 3);
        IPlayerAgent bot = clientBot
            ? BotSeat.Create(you, "Default", 1, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(you, bot);
        game.Place(game.Bob, "Opt", ZoneType.Hand);
        game.Place(you, "Island");
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var shock = game.Place(you, "Shock", ZoneType.Hand);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Place(you, "Mountain");

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        var chosen = Assert.IsAssignableFrom<Permanent>(action.Ability.Source);
        var untouched = ReferenceEquals(chosen, post) ? otherPost : post;
        var before = Charges(chosen);
        var untouchedBefore = Charges(untouched);
        var copies = game.Record<SpellCopiedEvent>();
        Assert.True(await game.ActAsync(you, action));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await ResolveTop(game);
        Assert.False(CastJudge.WorthActivatingNextCastCopy(
            Assert.Single(untouched.Abilities.OfType<ActivatedAbility>()), game.Context(you)));

        game.SetAgent(you, game.Script(you));
        Assert.True(await game.CastAsync(you, shock, game.Bob));
        game.Script(you).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Same(you, Assert.Single(copies).Spell.Controller);
        Assert.Equal(before - 3 + (before == 3 ? 1 : 0), Charges(chosen));
        Assert.Equal(untouchedBefore, Charges(untouched));
    }

    // CR 603.7: a removal worth more than the activation still waits for it, and the copy takes another victim.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSetUpTheCopyBeforeTheRemovalItIsFor(bool clientBot)
    {
        using var game = Table(4);
        var you = game.Alice;
        var post = Install(game, 3);
        var own = new[] { game.Place(you, "Serra Angel"), game.Place(you, "Grizzly Bears") };
        for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
        game.Place(you, "Murder", ZoneType.Hand);
        var victims = new[] { game.Place(game.Bob, "Hill Giant"), game.Place(game.Carol, "Hill Giant") };
        var copies = game.Record<SpellCopiedEvent>();
        game.SetAgent(you, clientBot
            ? BotSeat.Create(you, "Default", 1, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));

        await game.RunTurnAsync(you);

        Assert.Single(copies);
        Assert.All(victims, victim => Assert.Equal(ZoneType.Graveyard, victim.Zone));
        Assert.All(own, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
        Assert.Equal(1, Charges(post));
    }
}
