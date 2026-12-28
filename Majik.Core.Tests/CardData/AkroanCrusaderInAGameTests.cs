using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Color", "R")]
public sealed class AkroanCrusaderInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyItsControllersSpellAimedAtItCreatesAHastyRedSoldier(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var hero = (Creature)game.Place(game.Alice, "Akroan Crusader");
        var other = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Giant Growth", "G", hero);
        await game.ResolveAsync();
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Giant Growth", "G", other);
        await game.ResolveAsync();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        await Cast(game, game.Alice, "Opt", "U");
        await game.ResolveAsync();
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards().OfType<Creature>(), card => card.IsToken);

        await Cast(game, game.Alice, "Giant Growth", "G", hero);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Same(hero, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        await game.ResolveAsync();

        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Creature>(), card => card.IsToken);
        Assert.Equal((1, 1), (token.BasePower, token.BaseToughness));
        Assert.True(token.HasSubtype(CardSubtype.Soldier));
        Assert.Contains(token.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Haste");
        Assert.Equal(ManaColor.Red, Assert.Single(CardColors.GetColors(token)));
        Assert.Same(game.Alice, token.Controller);
    }

    private static async Task Cast(TestGame game, Majik.Core.Players.Player player, string name, string mana, params object[] targets)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, spell, targets));
    }
}
