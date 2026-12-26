using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class GroupFlashbackInAGameTests
{
    internal const string Past = "Past in Flames";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheSpellsInTheCastersGraveyardAtResolutionGainFlashback(int seats)
    {
        using var game = Table.New(Variant.Plain, ["Opt", "Island", "Opt"], atLeast: seats);
        var you = game.Alice;
        var past = game.Place(you, Past, ZoneType.Hand);
        var instant = game.Place(you, "Revitalize", ZoneType.Graveyard);
        var sorcery = game.Place(you, "Divination", ZoneType.Graveyard);
        var creature = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Revitalize", ZoneType.Graveyard);
        game.AddMana(you, "{3}{R}");
        Assert.True(await game.CastAsync(you, past));
        await game.ResolveAsync();

        var mill = game.Place(you, "Thought Scour", ZoneType.Hand);
        game.AddMana(you, "{U}");
        Assert.True(await game.CastAsync(you, mill, you));
        await game.ResolveAsync();
        var milled = you.Zones.Graveyard.CardsView.Where(card => card.Name == "Opt").ToArray();
        Assert.NotEmpty(milled);
        game.AddMana(you, "{4}{R}{W}{U}{U}");
        game.AddMana(game.Bob, "{1}{W}");
        Assert.Single(Offers(game, you, instant));
        Assert.Single(Offers(game, you, sorcery));
        Assert.Single(Offers(game, you, past)); // Its printed route only.
        Assert.All(milled, card => Assert.Empty(Offers(game, you, card)));
        Assert.Empty(Offers(game, you, creature));
        Assert.Empty(Offers(game, game.Bob, theirs));
    }

    internal static IEnumerable<PriorityAction.CastSpell> Offers(TestGame game, Player player, ICard card) =>
        OfferedPriorityActions.For(game.Context(player), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Where(action => ReferenceEquals(action.Card, card));
}
