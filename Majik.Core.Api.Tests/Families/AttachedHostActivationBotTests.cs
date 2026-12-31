using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachedHostActivationBotTests
{
    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task TheBotWaitsForAThreatAndBuysOneShield(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Serpent Skin");
        aura.AttachTo(host);
        var bot = Bot(game, client);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "GG");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", host);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        await game.ResolveAsync();
        Assert.True(host.IsPresentOnBattlefield);
        Assert.True(host.IsTapped);
        Assert.Equal(0, host.RegenerationShieldCount);
    }

    [Theory]
    [InlineData(false, 2, "Cooped Up", "2W", ZoneType.Exile)]
    [InlineData(true, 4, "Cooped Up", "2W", ZoneType.Exile)]
    [InlineData(false, 4, "Phantom Wings", "", ZoneType.Hand)]
    [InlineData(true, 2, "Phantom Wings", "", ZoneType.Hand)]
    public async Task TheBotRemovesTheOpponentsCreature(bool client, int seats, string name, string mana, ZoneType destination)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var body = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var aura = (Permanent)game.Place(game.Alice, name);
        aura.AttachTo(body);
        var bot = Bot(game, client);
        game.SetTurn(game.Alice);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        Assert.Equal(destination, body.Zone);
    }

    /// <summary>The token that follows the exile doesn't pay for the bot's own creature, and is no reason to exile one twice.</summary>
    [Theory]
    [InlineData(false, 2, "Sigarda's Imprisonment", "4W"), InlineData(true, 4, "Sigarda's Imprisonment", "4W")]
    [InlineData(false, 4, "Path to Redemption", "5"), InlineData(true, 2, "Path to Redemption", "5")]
    public async Task TheBotDoesNotExileItsOwnCreatureForAToken(bool client, int seats, string name, string mana)
    {
        foreach (var own in new[] { true, false })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var body = (Permanent)game.Place(own ? game.Alice : game.Bob, "Serra Angel");
            var aura = (Permanent)game.Place(game.Alice, name);
            aura.AttachTo(body);
            var bot = Bot(game, client);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, mana);
            game.AddMana(game.Alice, mana);

            if (!own)
            {
                var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
                Assert.Same(aura, action.Ability.Source);
                Assert.True(await game.ActAsync(game.Alice, action));
            }
            Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
            await game.ResolveAsync();
            Assert.Equal(own ? ZoneType.Battlefield : ZoneType.Exile, body.Zone);
        }
    }

    /// <summary>What an Aura does to its creature can wait for the main phase, where the mana may cast a creature instead.</summary>
    [Theory]
    [InlineData(2, "Cooped Up", "Plains", 3), InlineData(4, "Torture", "Swamp", 3)]
    [InlineData(2, "Disappear", "Island", 3), InlineData(4, "Path to Redemption", "Plains", 5)]
    public async Task TheClientBotKeepsItsManaForTheMainPhase(int seats, string name, string land, int lands)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var aura = (Permanent)game.Place(game.Alice, name);
        aura.AttachTo((Permanent)game.Place(game.Bob, "Hill Giant"));
        for (var i = 1; i < lands; i++) game.Place(game.Alice, land);
        game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, lands == 3 ? "Hill Giant" : "Fire Elemental", ZoneType.Hand);
        if (lands == 5) game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, Bot(game, client: true));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task TheBotUsesSecondWindToChangeCombat(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Second Wind");
        aura.AttachTo(attacker);
        var bot = Bot(game, client);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        var tap = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, tap.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, tap));
        await game.ResolveAsync();
        Assert.True(attacker.IsTapped);

        attacker.Untap();
        aura.Untap();
        aura.AttachTo(blocker);
        blocker.Tap();
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        var untap = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, untap.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, untap));
        await game.ResolveAsync();
        Assert.False(blocker.IsTapped);

        aura.Untap();
        aura.AttachTo(attacker);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, 3);
        LiveAttack.Declare(game.Alice, game.Bob, blocker);
        var stopBlock = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, stopBlock.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, stopBlock));
        await game.ResolveAsync();
        Assert.True(attacker.IsTapped);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task TheBotTapsAnAttackerOnlyWhileItHasPower(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        attacker.ClearSummoningSickness();
        var secondWind = (Permanent)game.Place(game.Alice, "Second Wind");
        secondWind.AttachTo(attacker);
        game.SetTurn(game.Alice);
        var transformation = await ScenarioKit.Cast(game, game.Alice, "Reprobation", "1W", attacker);
        await game.ResolveAsync();
        Assert.Equal(0, attacker.GetEffectivePower());

        var bot = Bot(game, client);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        ScenarioKit.Leave(game, transformation);
        Assert.Equal(6, attacker.GetEffectivePower());
        var tap = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(secondWind, tap.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, tap));
        await game.ResolveAsync();
        Assert.True(attacker.IsTapped);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task AGameWithARepeatableManaUntapEnds(bool client, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var aura = (Permanent)game.Place(game.Alice, "Freed from the Real");
        var dork = (Permanent)game.Place(game.Alice, "Birds of Paradise");
        aura.AttachTo(dork);
        dork.ClearSummoningSickness();
        dork.Tap();
        game.AddMana(game.Alice, "U");
        var bot = Bot(game, client);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2 + seats).WaitAsync(HangGuard.Bound);

        Assert.Same(game.Alice, result.Winner);
        Assert.True(dork.IsPresentOnBattlefield);
    }

    public static TheoryData<bool, int, string, string, bool> AuraCasts()
    {
        var cases = new TheoryData<bool, int, string, string, bool>();
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
            {
                cases.Add(client, seats, "Burden of Guilt", "W", true);
                cases.Add(client, seats, "Disappear", "2UU", true);
                cases.Add(client, seats, "Torture", "B", true);
                cases.Add(client, seats, "Regeneration", "1G", false);
                cases.Add(client, seats, "Freed from the Real", "2U", false);
                cases.Add(client, seats, "Phantom Wings", "1U", false);
            }
        return cases;
    }

    [Theory]
    [MemberData(nameof(AuraCasts))]
    public async Task TheBotCastsAnAuraOnTheCreatureItsAbilitiesFavor(bool client, int seats, string name, string mana, bool harmful)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var rival = (Permanent)game.Place(game.Bob, "Hill Giant");
        rival.ClearSummoningSickness();
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var bot = Bot(game, client);
        game.Script(game.Alice).OtherTargets = request => bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Same(harmful ? rival : own, aura.AttachedTo);

        if (name == "Burden of Guilt")
        {
            game.SetTurn(game.Bob, StepStateType.BeginningOfCombat, 2);
            game.AddMana(game.Alice, "1");
            var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
            Assert.Same(aura, action.Ability.Source);
            Assert.True(await game.ActAsync(game.Alice, action));
            await game.ResolveAsync();
            Assert.True(rival.IsTapped);
            Assert.False(own.IsTapped);
        }
        else if (name == "Torture")
        {
            game.SetTurn(game.Alice, StepStateType.PreCombatMain, 3);
            game.AddMana(game.Alice, "1B");
            var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
            Assert.Same(aura, action.Ability.Source);
            Assert.True(await game.ActAsync(game.Alice, action));
            await game.ResolveAsync();
            Assert.Equal(1, rival.Counters.Count(CounterType.MinusOneMinusOne));

            rival.ChangeController(game.Alice);
            game.SetTurn(game.Alice, StepStateType.PreCombatMain, 5);
            game.AddMana(game.Alice, "1B");
            Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
            Assert.Equal(1, rival.Counters.Count(CounterType.MinusOneMinusOne));
        }
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
