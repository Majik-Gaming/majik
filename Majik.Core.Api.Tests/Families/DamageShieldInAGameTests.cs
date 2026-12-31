using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageShieldInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SunfireBalmOnlyShieldsTheCyclingTargetWhenItsControllerAccepts(bool fourSeats, bool accepts)
    {
        using var game = WithDefinition("Sunfire Balm", fourSeats);
        var source = game.Place(game.Alice, "Sunfire Balm", ZoneType.Hand);
        var words = TriggeredWords.Of("When you cycle this card, you may prevent the next 1 damage that would be dealt to any target this turn.");
        await TriggeredLineGames.PlayCycling(game, game.Alice, game.Bob, words, source, accepts: accepts);

        var target = InstructionGame.Opponent(game, game.Alice);
        var life = target.LifeTotal;
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", target);
        await game.ResolveAsync();
        Assert.Equal(life - (accepts ? 2 : 3), target.LifeTotal);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 3)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 3)]
    [InlineData(true, true, 3)]
    public async Task SeparateShieldsCannotDeferMoreThanTheRemainingSourcesCanDeal(bool creature, bool combat, int firstPool)
    {
        using var game = new TestGame();
        var recipient = creature ? (object)game.Place(game.Bob, "Grizzly Bears") : game.Bob;
        var first = new FiniteDamageShield(recipient, firstPool);
        var second = new FiniteDamageShield(recipient, 1);
        game.Services.Replacements.Register(first);
        game.Services.Replacements.Register(second);
        var sources = Enumerable.Range(0, firstPool == 1 ? 2 : 3)
            .Select(index => game.Place(game.Alice, new Creature($"Source {index}", "", 2, 2))).ToArray();
        for (var choice = 0; choice < 6; choice++)
        {
            game.Script(game.Bob).QueueReplacementOrder(0);
            game.Script(game.Bob).QueueX(choice == 0 ? firstPool - (sources.Length - 1) : 0);
        }
        using var scope = game.Game.EnterScope();
        var hits = sources.Select((source, index) =>
            new DamageToDeal(recipient, index == 0 ? firstPool + 1 : 1, source, source.Ref)).ToArray();
        IReadOnlyList<DamageDealtEvent> dealt = combat ? game.Record<CombatDamageDealtEvent>() : game.Record<DamageDealtEvent>();
        await DamageFunnel.DealTogetherAsync(hits, ResolutionContext.For(game.Alice, null, game.Context(), null),
            game.Services.EventBus, combat: combat);

        Assert.Equal(hits.Sum(hit => hit.Amount) - firstPool - 1, dealt.Sum(hit => hit.Amount));
        Assert.Equal(0, first.RemainingPool);
        Assert.Equal(0, second.RemainingPool);
    }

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

    /// <summary>CR 615.7: the controller of the damaged creature divides the points, whoever made the shield.</summary>
    [Fact]
    public async Task TheDamagedCreaturesControllerIsAskedAndNotTheShieldsMaker()
    {
        var seat = new TestSeat();
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var damaged = game.Place(game.Carol!, new Creature("Wall", "", 0, 9));
        var healer = (Permanent)game.Place(game.Alice, "Loxodon Anchorite");
        healer.ClearSummoningSickness();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(healer.Abilities.OfType<ActivatedAbility>()), damaged));
        await game.ResolveAsync();
        foreach (var player in game.Players.Where(player => player != game.Carol)) game.Script(player).QueueX(1);
        game.Script(game.Carol!).QueueX(0);
        var first = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Bob, "Grizzly Bears");
        using var scope = game.Game.EnterScope();

        var amounts = await DamageFunnel.DealTogetherAsync([new(damaged, 2, first), new(damaged, 2, second)],
            ResolutionContext.For(game.Alice, null, game.Context(), null));

        Assert.Equal([2, 0], amounts.Select(hit => hit.Amount));
    }

    [Fact]
    public void AShieldAgainstCombatDamageIgnoresOtherDamage()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Hill Giant");
        var shield = new FiniteDamageShield(game.Bob, 2, combatOnly: true);
        game.Services.Replacements.Register(shield);
        using var scope = game.Game.EnterScope();

        Assert.Equal(3, DamageFunnel.Deal(game.Bob, 3, source));
        Assert.Equal(2, shield.RemainingPool);
        Assert.Equal(1, DamageFunnel.Deal(game.Bob, 3, source, combat: true));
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
