using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CommanderChoiceRedrawInAGameTests
{
    // CR 118.9: a free cast leaves the bot's mana for the spell that gains flashback. The cast check and the choice of
    // modes must agree on that, or the bot casts the spell and then takes a mode that does nothing for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotGivenAFreeCastCountsOnlyTheFlashbackCost(bool heuristic)
    {
        using var game = NewGame(2);
        var bolt = GoodHandAndABoltInTheGraveyard(game);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, Will, ZoneType.Library);
        var giant = game.Place(game.Bob, "Hill Giant");
        var cascade = game.Place(game.Alice, "Bituminous Blast", ZoneType.Hand);
        game.AddMana(game.Alice, "CCCBR");
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();

        Assert.True(await game.CastAsync(game.Alice, cascade, giant));
        SetBot(game, heuristic);
        await game.ResolveAsync();

        Assert.Contains(casts, cast => cast.Spell is Majik.Core.Spells.Spell { Card.Name: Will });
        Assert.True(bolt.Zone == ZoneType.Exile || bolt.RuntimeFlashbackChargesItsManaCost);
        Assert.Empty(draws);
        Assert.Empty(discards);
    }

    // Each copy would grant flashback to the others: the forecast must want a spell that uses the grant.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CopiesInTheGraveyardAreNoReasonToGrantFlashback(bool heuristic, bool withABolt)
    {
        using var game = NewGame(2);
        var bolt = GoodHandAndABoltInTheGraveyard(game);
        if (!withABolt) game.Alice.Zones.Graveyard.RemoveCard(bolt);
        for (var i = 0; i < 12; i++) game.Place(game.Alice, "Mountain");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, Will, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        var bot = SetBot(game, heuristic);

        var context = game.Context(game.Alice);
        Assert.Equal(withABolt, ModeJudge.Worthwhile(context, game.Alice, spell, context.SpellDefinitions!(spell, game.Alice)!));
        Assert.NotNull(await bot.ChoosePriorityActionAsync(context));
    }

    private static Card GoodHandAndABoltInTheGraveyard(TestGame game)
    {
        game.Place(game.Alice, (Permanent)Assert.Single(game.CommandersOf(game.Alice)));
        foreach (var name in new[] { "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Plains", "Plains" })
            game.Place(game.Alice, name, ZoneType.Hand);
        return game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
    }

    private static IPlayerAgent SetBot(TestGame game, bool heuristic)
    {
        IPlayerAgent bot = heuristic ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);
        foreach (var other in game.Players.Skip(1)) game.Script(other).QueueYesNo(false);
        return bot;
    }
}
