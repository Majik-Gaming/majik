using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

public sealed class DepartureConditionDamageTests
{
    [Theory]
    [InlineData("Burning-Eye Zubera", false)]
    [InlineData("Burning-Eye Zubera", true)]
    [InlineData("Rushing-Tide Zubera", false)]
    [InlineData("Rushing-Tide Zubera", true)]
    public async Task TheZuberaNeedsFourDamageActuallyDealtAcrossHits(string name, bool prevented)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var zubera = (Permanent)game.Place(game.Alice, name);
        zubera.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var third = (Permanent)game.Place(game.Carol, "Hill Giant");
        Assert.Equal(2, DamageFunnel.Deal(zubera, 2, other, bus: game.Services.Replacements,
            events: game.Services.EventBus));
        if (prevented) game.Services.Replacements.Register(new UnboundFinitePrevention(1));
        Assert.Equal(prevented ? 1 : 2, DamageFunnel.Deal(zubera, 2, third, bus: game.Services.Replacements,
            events: game.Services.EventBus));
        zubera.ClearMarkedDamage();

        var aims = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            aims++;
            Assert.Contains(game.Bob, request.LegalCandidates);
            return [game.Bob];
        };
        DiesDrawProof.Kill(game, zubera);
        Assert.Equal(prevented ? 0 : 1, game.Services.Triggers.PendingCount);
        var hand = game.Alice.Zones.Hand.Count;
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();
        var damages = name == "Burning-Eye Zubera";
        Assert.Equal(!prevented && damages ? 1 : 0, aims);
        Assert.Equal(life - (!prevented && damages ? 3 : 0), game.Bob.LifeTotal);
        Assert.Equal(hand + (!prevented && !damages ? 3 : 0), game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HawkeyeMustHaveDealtTheDamageInTheSameIncarnation(bool blink)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var hawkeye = (Permanent)game.Place(game.Alice, "Hawkeye, Avenging Archer");
        var victim = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var activation = hawkeye.Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.DealDamage });
        Assert.True(await game.ActivateAsync(game.Alice, activation, victim));
        await game.ResolveAsync();
        Assert.Equal(1, victim.MarkedDamage);
        var originalHawkeye = hawkeye.Ref;
        if (blink)
        {
            game.Leave(hawkeye, ZoneType.Exile);
            game.Services.Zones.MoveCardTo(hawkeye, ZoneType.Battlefield);
            Assert.NotEqual(originalHawkeye, hawkeye.Ref);
        }

        var hand = game.Alice.Zones.Hand.Count;
        DiesDrawProof.Kill(game, victim);
        Assert.Equal(blink ? 0 : 1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(hand + (blink ? 0 : 1), game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("When this creature enters, if 4 or more damage was dealt to it this turn, draw a card.")]
    [InlineData("When this creature dies, if 4 or more damage was dealt to them this turn, draw a card.")]
    [InlineData("Whenever a creature an opponent controls dies, if A Stranger dealt damage to it this turn, draw a card.")]
    [InlineData("When this creature enters, if it wasn't blocking, draw a card.")]
    [InlineData("When this creature dies, if they weren't blocking, draw a card.")]
    [InlineData("When this creature dies, if it wasn't destroyed, draw a card.")]
    public void ADepartureConditionRequiresTheNamedObjectAndTheEvent(string line) => Assert.Null(Read(line));

    [Fact]
    public async Task SubstitutingSacrificeForBlockingFailsTheGameByAssertion()
    {
        var blocking = Assert.IsType<TriggeredAbilityDef>(
            Read("When this creature dies, if it wasn't blocking, draw a card."));
        var sacrifice = Assert.IsType<TriggeredAbilityDef>(
            Read("When this creature dies, if it wasn't sacrificed, draw a card."));
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await Assert.ThrowsAnyAsync<XunitException>(() => DepartureConditionCardGame.PlayFixture(game, blocking, sacrifice));
    }

    [Fact]
    public async Task AChangedThresholdFailsTheGameByAssertion()
    {
        var four = Read("When this creature dies, if 4 or more damage was dealt to it this turn, draw a card.");
        var five = Read("When this creature dies, if 5 or more damage was dealt to it this turn, draw a card.");
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        await Assert.ThrowsAnyAsync<XunitException>(() => DepartureConditionCardGame.PlayFixture(game, four!, five));
    }

    private static TriggeredAbilityDef? Read(string line) => Grammar.Engine.ReadLine<TriggeredAbilityDef>(
        line, new CardEntity { Name = "Fixture Archer", TypeLine = "Creature — Human Archer", OracleText = line }, out _);
}
