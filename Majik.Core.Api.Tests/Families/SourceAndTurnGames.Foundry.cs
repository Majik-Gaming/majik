using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsReserveManaForTheFoundrysFollowUp(bool clientBot)
    {
        using var game = new TestGame();
        var foundry = (Permanent)game.Place(game.Alice, "Retrofitter Foundry");
        game.SetTurn(game.Alice);
        foundry.Tap();
        game.AddMana(game.Alice, "3");
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.AddMana(game.Alice, "2");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var ability = Assert.IsType<ActivatedAbility>(action.Ability);
        Assert.IsType<EffectDef.Untap>(Assert.IsType<ActivatedAbilityDef>(ability.Definition).Effect);
        Assert.Same(foundry, action.Ability.Source);
        var untaps = game.Record<PermanentUntappedEvent>();
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Same(foundry, Assert.Single(untaps).Permanent);
        Assert.True(foundry.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card.HasSubtype(CardSubtype.Servo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPassWhenTheStaffWouldDrawFromAnEmptyLibrary(bool clientBot)
    {
        using var game = new TestGame();
        var staff = (Permanent)game.Place(game.Alice, "Staff of Domination");
        game.SetTurn(game.Alice);
        staff.Tap();
        game.AddMana(game.Alice, "6");
        Assert.Equal(0, game.Alice.Zones.Library.Count);
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(staff.IsTapped);
        Assert.Equal(6, game.Alice.ManaPool.Total);
    }

    // CR 107.4f: two life for two damage is no gain; blue mana makes it one.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    public async Task BothBotsPayManaButNotLifeToMakeTheSouleaterUnblockable(bool clientBot, int life)
    {
        using var game = new TestGame(alice: new(Life: life));
        var source = (Permanent)game.Place(game.Alice, "Trespassing Souleater");
        source.ClearSummoningSickness();
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.AddMana(game.Alice, "U");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal(life, game.Alice.LifeTotal);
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
