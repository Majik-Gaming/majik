using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenPolicyInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AZeroBatchNeedsSomethingForTheRemainingInstruction(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var front = game.Place(you, "United Front", ZoneType.Hand);
        var white = new[] { game.Place(you, "Plains"), game.Place(you, "Plains") };
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.SetTurn(you);
        using (game.Game.EnterScope())
            foreach (var land in white.OfType<Permanent>()) land.Tap();
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        var context = game.Context(you);
        var definition = context.SpellDefinitions!(front, you)!;
        Assert.False(AnnouncedTokenPolicy.WorthCasting(context, front, definition));
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(context));

        game.Place(you, "Grizzly Bears");
        Assert.True(AnnouncedTokenPolicy.WorthCasting(game.Context(you), front, definition));
        Assert.Same(front, Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you))).Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConvokeDoesNotCastASpellThatOnlyCreatesZeroTokens(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var march = game.Place(you, "March of the Multitudes", ZoneType.Hand);
        game.Place(you, "Grizzly Bears");
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.SetTurn(game.Bob, StepStateType.End);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        var context = game.Context(you);
        Assert.False(AnnouncedTokenPolicy.WorthCasting(context, march, context.SpellDefinitions!(march, you)!));
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepeatableManaSourceIsWorthMoreThanOneTreasure(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var vault = game.Place(you, "Treasure Vault");
        for (var index = 0; index < 5; index++) game.Place(you, "Island");
        game.SetTurn(you);
        using (game.Game.EnterScope())
            foreach (var land in you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card != vault)) land.Tap();
        game.AddMana(you, "CC");
        var ability = Assert.Single(vault.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        Assert.False(AnnouncedTokenPolicy.WorthActivating(game.Context(you), ability));
        Assert.IsNotType<PriorityAction.ActivateAbility>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        game.AddMana(you, "CC");
        Assert.True(AnnouncedTokenPolicy.WorthActivating(game.Context(you), ability));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenOnlyCastUsesTheSpareMana(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.Place(you, "Plains");
        game.SetTurn(you);
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        game.AddMana(you, "CCCC");
        var x = await agent.ChooseXAsync(game.Context(you), card);
        Assert.Equal(4, x);
        await ScenarioKit.CastForX(game, you, card, x, "");
        await game.ResolveAsync();
        Assert.Equal(4, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(token => token.IsToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsHoldProtectionAndCanUseItWhenTheTeamWouldDie(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var card = game.Place(you, "Grand Crescendo", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        var ally = game.Place(you, "Grizzly Bears");
        foreach (var land in new[] { "Plains", "Plains", "Forest", "Forest" }) game.Place(you, land);
        game.SetTurn(you);
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Damnation", "2BB");
        var definition = game.Context(you).SpellDefinitions!(card, you);
        Assert.NotNull(definition);
        Assert.True(AnnouncedTokenPolicy.WorthCasting(game.Context(you), card, definition));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(card, cast.Card);
        game.SetAgent(you, agent);
        Assert.True(await game.ActAsync(you, cast));
        Assert.Equal(2, Assert.IsAssignableFrom<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenX);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(2, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(token => token.IsToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsCanProtectAnAttackerInTheirOwnCombatWithoutSpareMana(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var spell = game.Place(you, "Grand Crescendo", ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Craw Wurm");
        var blocker = (Permanent)game.Place(game.Bob, "Craw Wurm");
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.SetTurn(you, StepStateType.DeclareBlockers);
        using (game.Game.EnterScope())
        {
            LiveAttack.Declare(you, game.Bob, attacker);
            LiveAttack.Block(blocker, attacker);
        }
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        game.SetAgent(you, agent);
        Assert.True(await game.ActAsync(you, cast));
        Assert.Equal(0, Assert.IsAssignableFrom<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ChosenX);
        await game.ResolveAsync();
        Assert.True(CombatAbilities.HasIndestructible(attacker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastAndActivationReserveManaForAnOwnMainPhasePlay(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        var basket = game.Place(you, "Snake Basket");
        var activation = Assert.Single(basket.Abilities.OfType<ActivatedAbility>());
        game.Place(you, "Grizzly Bears", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.SetTurn(you);
        game.AddMana(you, "3GW");
        var context = game.Context(you);

        Assert.Equal(2, await agent.ChooseXAsync(context, card));
        var activationContext = context.WithSuggestedX(() => 5);
        // One generic and the green are reserved for Grizzly Bears.
        Assert.Equal(3, await agent.ChooseXAsync(activationContext, basket));
        Assert.True(AnnouncedTokenPolicy.WorthActivating(context, activation));
    }

    // CR 702.51a: a creature that can't attack yet pays for {1}, so the mana kept for the next play costs no tokens.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConvokePaysForTheBatchBesideTheManaThatIsKept(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var march = game.Place(you, "March of the Multitudes", ZoneType.Hand);
        game.Place(you, "Grizzly Bears", ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Plains", "Plains", "Forest", "Forest", "Forest" }) game.Place(you, land);
        for (var index = 0; index < 4; index++)
            Assert.IsAssignableFrom<Permanent>(game.Place(you, "Memnite")).HasSummoningSickness = true;
        game.SetTurn(you);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();

        // Six lands and four creatures, less three coloured mana and the two kept for Grizzly Bears.
        Assert.Equal(5, await agent.ChooseXAsync(game.Context(you), march));
    }
}
