using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachedHostActivationInAGameTests
{
    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task SerpentSkinRegeneratesItsCreature(int seats, bool changedController)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Serpent Skin");
        aura.AttachTo(host);
        if (changedController) host.ChangeController(game.Bob);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, KeywordLines.Mana("{G}"));

        var activation = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        await game.ResolveAsync();

        Assert.Equal(1, host.RegenerationShieldCount);
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", host);
        await game.ResolveAsync();
        Assert.True(host.IsTapped);
        Assert.True(host.IsPresentOnBattlefield);
        Assert.Equal(0, host.RegenerationShieldCount);
    }

    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task CarapaceCanBeThePrice(int seats, bool blink)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = PlaceAttached(game, "Carapace", host);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        if (blink)
        {
            game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield);
        }
        await game.ResolveAsync();

        Assert.Equal(blink ? 0 : 1, host.RegenerationShieldCount);
    }

    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task CoopedUpUsesTheCurrentHostOrItsLastKnownHost(int seats, bool moveAura)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var aura = PlaceAttached(game, "Cooped Up", first);
        game.AddMana(game.Alice, "2W");
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());

        Assert.Empty(ability.TargetRequests);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        if (moveAura) aura.AttachTo(second);
        else game.Services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
        var host = moveAura ? second : first;
        game.Services.Effects.Register(AbilityEffects.Grant(host, "Hexproof"));
        await game.ResolveAsync();

        Assert.Contains(host, game.Bob.Zones.Exile.CardsView);
        Assert.True((moveAura ? first : second).IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task SecondWindCanTapImmediatelyAndAnUntapConsumesStun(int seats, bool untap)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(untap ? game.Alice : game.Bob, "Grizzly Bears");
        var aura = PlaceAttached(game, "Second Wind", host);
        if (untap)
        {
            host.Tap();
            using var scope = game.Game.EnterScope();
            Majik.Core.Services.CountersService.Add(host, CounterType.Stun, 1);
        }
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>(), activation =>
            activation.Definition is ActivatedAbilityDef frame
            && (untap ? frame.Effect is EffectDef.Untap : frame.Effect is EffectDef.Tap));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.True(aura.IsTapped);
        Assert.True(host.IsTapped);
        Assert.Equal(0, host.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(2, "Phantom Wings"), InlineData(4, "Disappear")]
    public async Task ReturnUsesTheOwnersHands(int seats, string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ChangeController(game.Alice);
        var aura = PlaceAttached(game, name, host);
        if (name == "Disappear") game.AddMana(game.Alice, "U");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Contains(host, game.Bob.Zones.Hand.CardsView);
        Assert.DoesNotContain(host, game.Alice.Zones.Hand.CardsView);
        Assert.Equal(name == "Disappear" ? ZoneType.Hand : ZoneType.Graveyard, aura.Zone);
    }

    private static Permanent PlaceAttached(TestGame game, string name, Permanent host)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        source.AttachTo(host);
        game.SetTurn(game.Alice);
        return source;
    }
}
