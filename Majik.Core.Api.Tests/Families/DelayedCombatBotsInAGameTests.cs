using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DelayedCombatBotsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsCastVenomOnTheirOwnBlockerAndTradeUp(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        var venom = (Permanent)game.Place(game.Alice, "Venom", ZoneType.Hand);
        var bot = Bot(game.Alice, client, 593);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1GG");
        game.Script(game.Alice).OtherTargets = request =>
            bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(venom, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Same(own, venom.AttachedTo);

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.Single(blocks);
        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsKeepTheirCeremonialGuardAgainstAOnePowerAttacker(bool client, int seats)
    {
        using var game = Table.New(deck: ["Plains"], atLeast: seats);
        var guard = (Permanent)game.Place(game.Alice, "Ceremonial Guard", ZoneType.Hand);
        var attacker = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        attacker.ClearSummoningSickness();
        var bot = Bot(game.Alice, client, 594);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2R");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(guard, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.Empty(blocks);
        Assert.True(guard.IsPresentOnBattlefield);
        Assert.Equal(19, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(79)]
    [InlineData(89)]
    public async Task BothBotsFinishSeededFourSeatGamesAfterCastingDelayedCombatCards(int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 3).ToArray(), Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, Bot(player, client: i % 2 == 0, seed + i));
            game.Place(player, "Forest");
            game.Place(player, "Forest");
            game.Place(player, "Forest");
            game.Place(player, "Grizzly Bears");
            game.Place(player, i % 2 == 0 ? "Venom" : "Tangle Asp", ZoneType.Hand);
        }
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card.Name == "Venom");
        Assert.Contains(casts, cast => cast.Spell.Card.Name == "Tangle Asp");
        Assert.Single(game.Players, player => !player.HasLost);
    }

    // A card for a few points of damage is no trade; the last points of a player's life are (CR 704.5a).
    [Theory]
    [InlineData(false, 2, "Goblin Sappers", 30)]
    [InlineData(true, 2, "Goblin Sappers", 30)]
    [InlineData(false, 2, "Goblin Sappers", 2)]
    [InlineData(true, 4, "Goblin Sappers", 2)]
    [InlineData(false, 2, "Wings of Hubris", 30)]
    [InlineData(true, 2, "Wings of Hubris", 30)]
    [InlineData(false, 4, "Wings of Hubris", 2)]
    [InlineData(true, 2, "Wings of Hubris", 2)]
    public async Task BothBotsGiveUpTheirCreaturesToGetThroughOnlyForTheWin(bool client, int seats, string name, int life)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        var source = Ready(game, game.Alice, name);
        var attacker = Ready(game, game.Alice, "Hill Giant");
        if (name == "Wings of Hubris")
            using (game.Game.EnterScope()) source.AttachTo(attacker);
        foreach (var other in game.Players.Where(player => player != game.Alice))
        {
            Ready(game, other, "Birds of Paradise");
            using (game.Game.EnterScope()) other.SetLifeTotal(life);
        }
        var bot = Bot(game.Alice, client, 595);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice, turn: 3);
        if (name == "Goblin Sappers") game.AddMana(game.Alice, "RR");

        PriorityAction action;
        using (game.Game.EnterScope()) action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (life > 3) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(source, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
    }

    [Theory]
    [InlineData(false, "Ceremonial Guard", 20, false)]
    [InlineData(true, "Ceremonial Guard", 20, false)]
    [InlineData(false, "Ceremonial Guard", 3, true)]
    [InlineData(true, "Ceremonial Guard", 3, true)]
    [InlineData(false, "Windscouter", 20, true)]
    [InlineData(true, "Windscouter", 20, true)]
    public async Task BothBotsAttackWithACreatureItsOwnAttackDestroysOnlyForTheWin(bool client, string name, int life, bool attacks)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: 2);
        var own = Ready(game, game.Alice, name);
        using (game.Game.EnterScope()) game.Bob.SetLifeTotal(life);
        var bot = Bot(game.Alice, client, 596);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 3);
        CombatPlan plan;
        using (game.Game.EnterScope()) plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [own]);
        Assert.Equal(attacks, plan.Attackers.Any(pair => pair.Attacker == own));
    }

    // One of these creatures on a wide board costs a bounded number of comparisons and changes only its own block.
    [Theory]
    [InlineData("Hill Giant", 0)]
    [InlineData("Thicket Basilisk", 60)]
    public async Task AWideBlockComparesOnlyTheCreaturesTheseAbilitiesAreAbout(string first, int most)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: 2);
        var attackers = Enumerable.Range(0, 30).Select(_ => Ready(game, game.Bob, "Hill Giant")).ToArray();
        var own = Enumerable.Range(0, 30).Select(i => Ready(game, game.Alice, i == 0 ? first : "Hill Giant")).ToArray();
        await WatchedAttackCohortInAGameTests.Declare(game, game.Bob, [.. attackers.Select(a => (a, (object)game.Alice))]);
        using var scope = game.Game.EnterScope();
        var request = new BlockRequest(game.Alice, attackers, own);
        var plan = new BlockPlan([.. Enumerable.Range(1, 20).Select(i => new BlockerDeclaration(own[i], attackers[i]))]);

        var chosen = DelayedCombatValue.Choose(request, plan, out var forecasts);

        Assert.InRange(forecasts, most == 0 ? 0 : 1, most);
        Assert.Equal(plan.Blockers, chosen.Blockers.Where(pair => pair.Blocker != own[0]));
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
