using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageShieldInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MendingHandsProtectsOnlyItsChosenPlayer(bool fourSeats)
    {
        using var game = WithDefinition("Mending Hands", fourSeats);
        await ScenarioKit.Cast(game, game.Alice, "Mending Hands", "W", game.Alice);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        await game.ResolveAsync();
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HoldAtBayProtectsTheChosenCreatureAndIgnoresOtherHits(bool fourSeats)
    {
        using var game = WithDefinition("Hold at Bay", fourSeats);
        var chosen = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var other = (Creature)game.Place(game.Alice, "Runeclaw Bear");
        await ScenarioKit.Cast(game, game.Alice, "Hold at Bay", "1W", chosen);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", other);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", chosen);
        await game.ResolveAsync();
        Assert.Equal(0, chosen.Damage);
        Assert.Equal(4, Assert.Single(game.Services.Replacements.Registered<DamageIntent>().OfType<FiniteDamageShield>()).RemainingPool);
    }

    [Fact]
    public async Task ATargetThatBlinkedBeforeResolutionGetsNoShield()
    {
        using var game = WithDefinition("Hold at Bay", fourSeats: false);
        var chosen = (Creature)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Hold at Bay", "1W", chosen);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(chosen, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Battlefield);
        }
        await game.ResolveAsync();
        Assert.Empty(game.Services.Replacements.Registered<DamageIntent>().OfType<FiniteDamageShield>());
    }

    [Fact]
    public async Task TheShieldFollowsAStolenCreatureButNotAReenteredOne()
    {
        using var game = WithDefinition("Hold at Bay", fourSeats: false);
        var chosen = (Creature)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Hold at Bay", "1W", chosen);
        await game.ResolveAsync();

        using var scope = game.Game.EnterScope();
        chosen.ChangeController(game.Bob);
        var source = game.Place(game.Alice, "Runeclaw Bear");
        Assert.Equal(0, DamageFunnel.Deal(chosen, 1, source));
        game.Services.Zones.MoveCard(chosen, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Battlefield);
        Assert.Equal(1, DamageFunnel.Deal(chosen, 1, source));
        Assert.Equal(1, chosen.Damage);
    }


    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 0, 2)]
    public async Task APlainDamageBatchAsksHowMuchOfEachSourceToPrevent(int firstShare, int lifeLost, int poison)
    {
        using var game = new TestGame();
        var normal = game.Place(game.Alice, "Grizzly Bears");
        var infect = game.Place(game.Alice, "Ichorclaw Myr");
        var shield = new FiniteDamageShield(game.Bob, 2);
        game.Services.Replacements.Register(shield);
        game.Script(game.Bob).QueueX(firstShare);
        using var scope = game.Game.EnterScope();

        var amounts = await DamageFunnel.DealTogetherAsync([new(game.Bob, 2, normal), new(game.Bob, 2, infect)],
            ResolutionContext.For(game.Alice, null, game.Context(), null));

        Assert.Equal([lifeLost, poison], amounts.Select(hit => hit.Amount));
        Assert.Equal(20 - lifeLost, game.Bob.LifeTotal);
        Assert.Equal(poison, game.Bob.PoisonCounters);
        Assert.Equal(0, shield.RemainingPool);
    }

    [Fact]
    public async Task PreviewAndUnpreventableDamageLeaveTheShieldAvailable()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Grizzly Bears");
        var bus = game.Services.Replacements;
        var shield = new FiniteDamageShield(game.Bob, 3);
        bus.Register(shield);
        var hit = new DamageIntent(source, 3, TargetPlayer: game.Bob);
        Assert.Null(bus.PreviewDamageSequence(greatest: false)(hit));
        Assert.Equal(3, shield.RemainingPool);
        Assert.Equal(3, bus.Apply(hit with { CantBePrevented = true })!.Amount);
        Assert.Equal(3, shield.RemainingPool);
        await game.PlayOnAsync(game.Alice, 1, 1);
        Assert.DoesNotContain(shield, bus.Registered<DamageIntent>());
    }

    private static TestGame WithDefinition(string name, bool fourSeats)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(card);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var seat = new TestSeat(Deck: ["Mountain", "Plains"]);
        var extra = fourSeats ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [card.Name] = generated.Card!.Definition });
    }
}
