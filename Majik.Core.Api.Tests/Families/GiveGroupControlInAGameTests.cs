using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Observers see simultaneous transfers, and the untap and haste steps keep the same group of surviving targets.")]
public sealed partial class GiveGroupControlInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task Cast(TestGame game, string name, string mana)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Homeward Path", 2)]
    public async Task TheOwnersGetAllCreaturesIncludingTokensAtTheSameTime(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var path = Put(game, game.Alice, "Homeward Path");
        var bear = Put(game, foe, "Grizzly Bears");
        var token = (Permanent)TokenFactory.CreateOnBattlefield(new(1, 1, [CardSubtype.Goblin]), game.Alice, game.Services.Zones);
        var stone = Put(game, foe, "Mind Stone");
        game.SetTurn(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(token, foe));
        game.Services.Effects.Register(ControlEffects.Gain(stone, game.Alice));
        var bearRef = bear.Ref;
        var tokenRef = token.Ref;
        var observations = 0;
        game.Services.EventBus.Subscribe<ContinuousEffectAddedEvent>(added =>
        {
            if (added.Effect.Layer != Layer.Control) return;
            observations++;
            Assert.Same(foe, bear.Controller);
            Assert.Same(game.Alice, token.Controller);
            Assert.Contains(bear, foe.Zones.Battlefield.CardsView);
            Assert.DoesNotContain(bear, game.Alice.Zones.Battlefield.CardsView);
            Assert.Contains(token, game.Alice.Zones.Battlefield.CardsView);
            Assert.DoesNotContain(token, foe.Zones.Battlefield.CardsView);
        });
        var ability = Assert.Single(path.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.True(path.IsTapped);
        Assert.Equal(2, observations);
        Assert.Equal(bearRef, bear.Ref);
        Assert.Equal(tokenRef, token.Ref);
        Assert.Same(game.Alice, stone.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Brooding Saurian", 1)]
    public async Task EveryEndStepReturnsNontokensToTheirOwners(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var artifact = Put(game, foe, "Mind Stone");
        var land = Put(game, game.Alice, "Forest");
        var token = (Permanent)TokenFactory.CreateOnBattlefield(new(1, 1, [CardSubtype.Goblin]), foe, game.Services.Zones);
        var saurian = Put(game, game.Alice, "Brooding Saurian");
        game.Services.Effects.Register(ControlEffects.Gain(artifact, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(land, foe));
        game.Services.Effects.Register(ControlEffects.Gain(token, game.Alice));
        game.SetTurn(foe);
        await game.BeginStepAsync(StepStateType.End);

        Assert.Same(foe, artifact.Controller);
        Assert.Same(game.Alice, land.Controller);
        Assert.Same(game.Alice, token.Controller);
        Assert.Same(game.Alice, saurian.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Brand", 1)]
    public async Task BrandReturnsPermanentsYouOwnIncludingTokensAndLands(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var land = Put(game, game.Alice, "Island");
        var token = (Permanent)TokenFactory.CreateOnBattlefield(new(1, 1, [CardSubtype.Goblin]), game.Alice, game.Services.Zones);
        var kept = Put(game, foe, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(land, foe));
        game.Services.Effects.Register(ControlEffects.Gain(token, foe));
        game.Services.Effects.Register(ControlEffects.Gain(kept, game.Alice));
        game.SetTurn(foe, StepStateType.End);
        await Cast(game, "Brand", "R");

        Assert.Same(game.Alice, land.Controller);
        Assert.Same(game.Alice, token.Controller);
        Assert.Same(game.Alice, kept.Controller);
        var late = Put(game, game.Alice, "Mountain");
        game.Services.Effects.Register(ControlEffects.Gain(late, foe));
        Assert.Same(foe, late.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Sky Swallower", 2)]
    public async Task OnlyYourOtherPermanentsGoToTheChosenOpponent(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var land = Put(game, game.Alice, "Island");
        var artifact = Put(game, game.Alice, "Mind Stone");
        var other = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Equal(game.Players.Skip(1).Select(player => player.Id).Order(),
                request.LegalCandidates.OfType<Player>().Select(player => player.Id).Order());
            return [foe];
        });
        var source = await game.EnterAsync(game.Alice, "Sky Swallower");
        await game.ResolveAsync();

        Assert.Same(game.Alice, source.Controller);
        Assert.Same(foe, land.Controller);
        Assert.Same(foe, artifact.Controller);
        Assert.Same(game.Bob, other.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Aura Thief", 2)]
    public async Task AnAuraChangesControllerWithoutChangingWhatItEnchants(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var source = Put(game, game.Alice, "Aura Thief");
        var bears = Put(game, foe, "Grizzly Bears");
        var aura = Put(game, foe, "Pacifism");
        aura.AttachTo(bears);
        var anthem = Put(game, foe, "Glorious Anthem");
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Same(game.Alice, aura.Controller);
        Assert.Same(game.Alice, anthem.Controller);
        Assert.Same(foe, bears.Controller);
        Assert.Same(bears, aura.AttachedTo);
    }
}
