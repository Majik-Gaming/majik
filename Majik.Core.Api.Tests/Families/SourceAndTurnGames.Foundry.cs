using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFoundryUntapsBetweenAllThreeTokenRecipes(int seats)
    {
        const string name = "Retrofitter Foundry";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var foundry = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        async Task Make(string mana, CardSubtype makes, Permanent? costs = null)
        {
            if (mana.Length > 0) game.AddMana(game.Alice, mana);
            if (costs is not null) game.Script(game.Alice).QueueChoice(_ => [costs]);
            var ability = Assert.Single(foundry.Abilities.OfType<ActivatedAbility>(), ability =>
                ability.Definition is ActivatedAbilityDef { Effect: EffectDef.CreateCreatureTokens token } && token.Subtypes.Contains(makes));
            Assert.True(await game.ActivateAsync(game.Alice, ability));
            Assert.True(foundry.IsTapped);
            if (costs is not null) Assert.False(costs.IsPresentOnBattlefield);
            await game.ResolveAsync();
        }

        async Task Untap()
        {
            game.AddMana(game.Alice, "3");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(foundry.Abilities.OfType<ActivatedAbility>(),
                ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Untap })));
            await game.ResolveAsync();
            Assert.False(foundry.IsTapped);
        }

        Permanent Token(CardSubtype subtype) => Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(),
            card => card.IsToken && card.HasSubtype(subtype));

        await Make("2", CardSubtype.Servo);
        var servo = Token(CardSubtype.Servo);
        Assert.Equal((1, 1), (servo.GetEffectivePower(), servo.GetEffectiveToughness()));
        Assert.True(servo.HasType(CardType.Artifact));
        await Untap();
        await Make("1", CardSubtype.Thopter, servo);
        var thopter = Token(CardSubtype.Thopter);
        Assert.True(CombatAbilities.HasFlying(thopter));
        Assert.Equal((1, 1), (thopter.GetEffectivePower(), thopter.GetEffectiveToughness()));
        Assert.True(thopter.HasType(CardType.Artifact));
        await Untap();
        await Make("", CardSubtype.Construct, thopter);
        var construct = Token(CardSubtype.Construct);
        Assert.Equal((4, 4), (construct.GetEffectivePower(), construct.GetEffectiveToughness()));
        Assert.True(construct.HasType(CardType.Artifact));
        Assert.Equal([servo, thopter], sacrifices.Select(e => e.SacrificedCard));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AOnceEachTurnUntapStaysSpentAfterChangingControllers(int seats)
    {
        const string name = "Locust Swarm";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var swarm = (Permanent)game.Place(game.Alice, name);
        var ability = Assert.Single(swarm.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Untap });
        swarm.Tap();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.False(swarm.IsTapped);

        swarm.ChangeController(game.Bob);
        swarm.Tap();
        game.AddMana(game.Bob, "G");
        var stillSpent = Assert.Single(swarm.Abilities.OfType<ActivatedAbility>(),
            candidate => candidate.Definition is ActivatedAbilityDef { Effect: EffectDef.Untap });
        Assert.False(await game.ActivateAsync(game.Bob, stillSpent));
        Assert.True(swarm.IsTapped);
    }
}
