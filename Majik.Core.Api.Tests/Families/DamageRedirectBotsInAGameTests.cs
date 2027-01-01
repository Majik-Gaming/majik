using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageRedirectBotsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotKeepsAnAttackerHomeWhenAnOpposingPariahWouldKillIt(bool client, int seats)
    {
        using var game = Open(seats);
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        foreach (var foe in game.Players.Skip(1))
            ((Permanent)game.Place(foe, "Pariah")).AttachTo(attacker);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);

        Assert.Empty((await Bot(game.Alice, client).DeclareAttackersAsync(game.Context(game.Alice), [attacker])).Attackers);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task AttackingAnOpposingGiantIsWorthwhileWhenTheDamageKillsIt(bool client, int seats)
    {
        using var game = Open(seats);
        using var scope = game.Game.EnterScope();
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var giant = (Permanent)game.Place(game.Bob, "Palisade Giant");
        giant.Tap();
        foreach (var foe in game.Players.Skip(2))
            ((Permanent)game.Place(foe, "Palisade Giant")).Tap();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var bot = Bot(game.Alice, client);

        Assert.Empty((await bot.DeclareAttackersAsync(game.Context(game.Alice), [attacker])).Attackers);
        DamageFunnel.Deal(giant, 4, attacker);
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [attacker]);

        Assert.Same(game.Bob, Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task AStandingGiantSparesTheBotAChumpBlock(bool client, int seats)
    {
        using var game = Open(seats);
        var giant = (Permanent)game.Place(game.Alice, "Palisade Giant");
        giant.Tap();
        var chump = (Permanent)game.Place(game.Alice, "Memnite");
        var attacker = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        game.Alice.SetLifeTotal(3);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);

        Assert.Empty((await Bot(game.Alice, client).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [chump])).Blockers);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ALinkedCreatureIsNoBlockerWhenItsDamageTakesTheLastLife(bool client, int seats)
    {
        using var game = Open(seats);
        var linked = (Permanent)game.Place(game.Alice, "Wall of Stone");
        ((Permanent)game.Place(game.Bob, "Treacherous Link")).AttachTo(linked);
        var chump = (Permanent)game.Place(game.Alice, "Memnite");
        var attacker = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        game.Alice.SetLifeTotal(3);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);

        var plan = await Bot(game.Alice, client).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [linked, chump]);

        Assert.Same(chump, Assert.Single(plan.Blockers).Blocker);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ALinkedCreatureStaysHomeWhenItsBlockerTakesTheLastLife(bool client, int seats)
    {
        using var game = Open(seats);
        var linked = (Permanent)game.Place(game.Alice, "Axebane Beast");
        ((Permanent)game.Place(game.Bob, "Treacherous Link")).AttachTo(linked);
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, "Hill Giant");
        game.Alice.SetLifeTotal(3);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);

        Assert.Empty((await Bot(game.Alice, client).DeclareAttackersAsync(game.Context(game.Alice), [linked])).Attackers);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheMonolithNamesTheCreatureInTheFightAndIsPaidForOnce(bool client, int seats)
    {
        using var game = Open(seats);
        var body = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Jade Monolith");
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, "Rumbling Baloth");
        var fighter = (Permanent)game.Place(game.Players[^1], "Air Elemental");
        game.SetTurn(game.Players[^1], StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Players[^1], game.Alice, fighter);
        LiveAttack.Block(body, fighter);
        game.AddMana(game.Alice, "6");
        var bot = SeatBot(game, client);

        var activation = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.ActAsync(game.Alice, activation));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, seat => AgentRegistry.Get(seat), game.Context(game.Alice));

        var redirection = Assert.Single(game.Services.Replacements.Registered<DamageIntent>().OfType<DamageRedirection>());
        Assert.Same(fighter, redirection.ChosenSource?.Card);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    public static TheoryData<bool, int, string, string, bool> Auras()
    {
        var rows = new TheoryData<bool, int, string, string, bool>();
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
            {
                rows.Add(client, seats, "Pariah", "2W", false);
                rows.Add(client, seats, "Pariah", "2W", true);
                rows.Add(client, seats, "Treacherous Link", "1B", false);
            }
        return rows;
    }

    [Theory]
    [MemberData(nameof(Auras))]
    public async Task TheBotCastsTheAuraOnAnOpponentOrASafePariahHost(bool client, int seats, string title, string mana, bool onOwn)
    {
        using var game = Open(seats);
        var own = (Permanent)game.Place(game.Alice, onOwn ? "Darksteel Myr" : "Hill Giant");
        var rival = (Permanent)game.Place(game.Bob, onOwn ? "Slippery Bogle" : "Rumbling Baloth");
        var aura = (Permanent)game.Place(game.Alice, title, ZoneType.Hand);
        var bot = SeatBot(game, client);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(aura, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Same(onOwn ? own : rival, aura.AttachedTo);
    }

    [Theory]
    [InlineData(false, 2, 2)]
    [InlineData(true, 2, 5)]
    [InlineData(false, 4, 5)]
    [InlineData(true, 4, 2)]
    public async Task GideonsSacrificeKeepsTheWalkersLoyaltyWhenAHostCanTakeTheHit(bool client, int seats, int loyalty)
    {
        using var game = Open(seats);
        var walker = (Permanent)game.Place(game.Alice, new Planeswalker("Defending walker", "{4}{W}", loyalty));
        var host = (Permanent)game.Place(game.Alice, "Darksteel Myr");
        var shield = game.Place(game.Alice, "Gideon's Sacrifice", ZoneType.Hand);
        game.Alice.SetLifeTotal(2);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        game.AddMana(game.Alice, "W");
        var bot = SeatBot(game, client);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(shield, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, walker.Zone);
        Assert.Equal(loyalty, walker.GetEffectiveLoyalty());
        Assert.Equal(3, host.MarkedDamage);
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, true)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, false)]
    public async Task PaidRedirectionsWaitForDamageAndAreUsedOnce(bool client, int seats, bool monolith)
    {
        using var game = Open(seats);
        var body = (Permanent)game.Place(game.Alice, monolith ? "Mirran Crusader" : "Wall of Stone");
        var shield = game.Place(game.Alice, monolith ? "Jade Monolith" : "General's Regalia");
        game.Alice.SetLifeTotal(monolith ? 20 : 2);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "6");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", monolith ? body : game.Alice);
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(shield, activation.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, activation));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, seat => AgentRegistry.Get(seat), game.Context(game.Alice));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();

        Assert.Equal(monolith ? 17 : 2, game.Alice.LifeTotal);
        Assert.Equal(monolith ? 0 : 3, body.MarkedDamage);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheBotSeesWhetherRedirectedCombatDamageReachesAShieldedCreature(bool client, bool unpreventable)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var host = (Permanent)game.Place(game.Alice, "Palisade Giant");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        CountersService.Add(host, CounterType.Shield);
        var chump = (Permanent)game.Place(game.Alice, "Memnite");
        if (unpreventable)
        {
            // With six damage already marked, the redirected hit will kill the Giant if it isn't blocked.
            CountersService.Remove(host, CounterType.Shield);
            Assert.Equal(6, DamageFunnel.Deal(host, 6, attacker));
            CountersService.Add(host, CounterType.Shield);
            DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        }
        game.Alice.SetLifeTotal(2);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);

        var preview = StandingDamageForecast.Preview(game.Alice, static _ => false)!;
        var hit = preview(attacker, game.Alice, 3, attacker, null, wasBlocked: false, strikeStep: 2);
        Assert.Equal(unpreventable ? 3 : 0, hit.Amount);
        if (unpreventable) Assert.Same(host, hit.Target);

        // Two hits in one strike see the same shield. A later strike sees it spent.
        Assert.Equal(hit.Amount, preview(attacker, game.Alice, 3, attacker, null, wasBlocked: false, strikeStep: 2).Amount);
        var next = preview(attacker, game.Alice, 3, attacker, null, wasBlocked: false, strikeStep: 3);
        Assert.Equal(3, next.Amount);
        Assert.Same(host, next.Target);
        Assert.Equal(1, host.Counters.Count(CounterType.Shield));
        var plan = await Bot(game.Alice, client).DeclareBlockersAsync(game.Context(game.Alice), [attacker], [chump]);
        if (unpreventable) Assert.Same(chump, Assert.Single(plan.Blockers).Blocker);
        else Assert.Empty(plan.Blockers);

        // Play the unblocked attack to check the forecast even when the bot would choose to block.
        LiveAttack.End(game.Bob);
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(BlockPlan.None);
        var hits = game.Record<CombatDamageDealtEvent>();
        var spent = game.Record<CountersRemovedEvent>();
        await game.RunTurnAsync(game.Bob);

        Assert.Equal(2, game.Alice.LifeTotal);
        Assert.Equal(unpreventable ? 3 : 0, hits.Where(e => e.TargetCard == host).Sum(e => e.Amount));
        Assert.Single(spent, entry => entry.Target == host && entry.CounterType == CounterType.Shield);
        Assert.Equal(unpreventable ? ZoneType.Graveyard : ZoneType.Battlefield, host.Zone);
    }

    public static TheoryData<bool, int, int> Seeds()
    {
        var rows = new TheoryData<bool, int, int>();
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
                foreach (var seed in new[] { 7, 41, 73 })
                    rows.Add(client, seats, seed);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task BothBotsFinishSeededGamesWithRedirectionCards(bool client, int seats, int seed)
    {
        TestSeat Deck() => new(Life: 10, Deck:
            ["Plains", "Mountain", "Swamp", "Plains", "Mountain", "Swamp", "Plains", "Mountain", "Swamp",
                "Beacon of Destiny", "General's Regalia", "Pariah", "Treacherous Link", "Gideon's Sacrifice",
                "Lightning Bolt", "Rumbling Baloth", "Hill Giant", "Wind Drake", "Child of Night"]);
        var extra = seats == 4 ? Deck() : null;
        using var game = new TestGame(Deck(), Deck(), extra, seed, dave: extra, playersGame: seats == 4);
        foreach (var player in game.Players)
        {
            foreach (var land in new[] { "Plains", "Plains", "Mountain", "Swamp" }) game.Place(player, land);
            game.Place(player, "Beacon of Destiny");
            game.Place(player, "Hill Giant");
            game.Place(player, "Pariah", ZoneType.Hand);
            game.Place(player, "Lightning Bolt", ZoneType.Hand);
            game.SetAgent(player, Bot(player, client, seed));
        }
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 100).WaitAsync(HangGuard.Bound);

        Assert.True(result.Standing.Rows.Count(row => row.Left is null) <= 1, $"Game reached the turn limit at {result.TurnsPlayed} turns.");
        Assert.Equal(seats, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card.Name is "Pariah" or "Treacherous Link" or "Gideon's Sacrifice" or "General's Regalia");
        Assert.Empty(faults.Faults);
    }

    private static TestGame Open(int seats) => EnteredThisTurnInAGameTests.NewGame(seats);

    private static IPlayerAgent SeatBot(TestGame game, bool client)
    {
        var bot = Bot(game.Alice, client);
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed = 31) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
