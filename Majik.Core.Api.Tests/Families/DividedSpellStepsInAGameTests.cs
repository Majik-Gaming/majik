using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DividedSpellStepsInAGameTests
{
    internal const string Opus = "Magma Opus";
    private const string Mana = "6UR";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task OnlySurvivingSharesAndTapTargetsResolveBeforeCreationAndDraw(int seats)
    {
        using var game = Table(seats);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var island = (Permanent)game.Place(game.Bob, "Island");
        var spell = BuiltOpus(game);

        await Cast(game, spell, [bear, game.Bob], [bear, island], [3, 1]);
        await ScenarioKit.Cast(game, game.Bob, "Unsummon", "U", bear);

        var order = new List<string>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit => order.Add($"damage {hit.Amount}"));
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(tap => order.Add($"tap {tap.Permanent.Name}"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true })
                order.Add("token");
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => order.Add("draw"));
        await game.ResolveAsync();

        Assert.Equal(new[] { "damage 1", "tap Island", "token", "draw", "draw" }, order);
        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.True(island.IsTapped);
        AssertElementals(game, count: 1);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static ICard BuiltOpus(TestGame game)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(Opus)!;
        var generated = DefinitionGenerator.Generate(printed);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
    }

    private static async Task Cast(TestGame game, ICard spell, object[] damage, object[] tap, int[] split)
    {
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueTargets(damage);
        game.Script(game.Alice).QueueTargets(tap);
        if (split.Length > 0) game.Script(game.Alice).QueueDamageDivision(split);
        Assert.True(await game.CastAsync(game.Alice, spell));
    }

    private static void AssertElementals(TestGame game, int count)
    {
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(token => token.IsToken).ToArray();
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Elemental Token", token.Name);
            Assert.Equal((4, 4), (token.Power, token.Toughness));
            Assert.Equal(new[] { ManaColor.Blue, ManaColor.Red }, token.GetEffectiveColors().Order());
        });
    }
}
