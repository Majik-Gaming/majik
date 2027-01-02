using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificeReviewInAGameTests
{
    [Theory]
    [InlineData(2, "stays")]
    [InlineData(2, "dies")]
    [InlineData(2, "returns")]
    [InlineData(4, "stays")]
    [InlineData(4, "dies")]
    [InlineData(4, "returns")]
    public async Task ObliteratorReadsTheDealersControllerAtResolution(int seats, string departure)
    {
        using var game = Table(seats);
        var owner = game.Bob;
        var newController = seats == 4 ? game.Carol : game.Alice;
        var obliterator = (Permanent)game.Place(game.Alice, "Phyrexian Obliterator");
        var dealer = (Permanent)game.Place(owner, "Grizzly Bears");
        for (var i = 0; i < 3; i++)
        {
            game.Place(owner, "Forest");
            game.Place(newController, "Island");
        }
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        using (game.Game.EnterScope())
        {
            DamageFunnel.Deal(obliterator, 2, dealer, combat: true);
            if (departure == "returns")
            {
                game.Services.Zones.MoveCardTo(dealer, ZoneType.Exile);
                game.Services.Zones.MoveCardTo(dealer, ZoneType.Battlefield, newController);
            }
            else
            {
                dealer.ChangeController(newController);
                if (departure == "dies") game.Services.Zones.MoveCardTo(dealer, ZoneType.Graveyard);
            }
        }

        await game.ResolveAsync();

        Assert.Equal(2, sacrifices.Count);
        var expected = departure == "returns" ? owner : newController;
        Assert.All(sacrifices, item => Assert.Same(expected, item.SacrificingPlayer));
    }

    [Theory]
    [InlineData("Belltower Sphinx", 2, false)]
    [InlineData("Belltower Sphinx", 2, true)]
    [InlineData("Belltower Sphinx", 4, false)]
    [InlineData("Belltower Sphinx", 4, true)]
    [InlineData("Reaper of Sheoldred", 2, false)]
    [InlineData("Reaper of Sheoldred", 2, true)]
    [InlineData("Reaper of Sheoldred", 4, false)]
    [InlineData("Reaper of Sheoldred", 4, true)]
    public async Task SimultaneousSourcesEachNameTheirOwnController(string watcherName, int seats, bool leaves)
    {
        using var game = Table(seats);
        var newController = seats == 4 ? game.Carol : game.Alice;
        var watcher = (Permanent)game.Place(game.Alice, watcherName);
        var changing = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var unchanged = (Permanent)game.Place(game.Bob, "Memnite");
        var beforeBob = game.Bob.Zones.Library.Count;
        var beforeNew = newController.Zones.Library.Count;
        using (game.Game.EnterScope())
        {
            var resolution = ResolutionContext.For(game.Bob, null, game.Context(game.Bob), null, default);
            await DamageFunnel.DealTogetherAsync([new(watcher, 2, changing), new(watcher, 1, unchanged)], resolution);
            changing.ChangeController(newController);
            if (leaves) game.Services.Zones.MoveCardTo(changing, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        if (watcherName == "Belltower Sphinx")
        {
            Assert.Equal(beforeBob - 1, game.Bob.Zones.Library.Count);
            Assert.Equal(beforeNew - 2, newController.Zones.Library.Count);
        }
        else
        {
            Assert.Equal(1, game.Bob.PoisonCounters);
            Assert.Equal(1, newController.PoisonCounters);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TephradermFindsTheControllerOfTheSpellThatLeftTheStack(int seats)
    {
        using var game = Table(seats);
        var caster = game.Bob;
        game.SetTurn(caster);
        game.Place(caster, "Mountain");
        var watcher = game.Place(game.Alice, "Tephraderm");
        var shock = game.Place(caster, "Shock", ZoneType.Hand);

        Assert.True(await game.CastAsync(caster, shock, watcher));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, shock.Zone);
        Assert.Equal(18, caster.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MichikoKeepsThePlayerNamedByTheDamageEvent(int seats)
    {
        using var game = Table(seats);
        var owner = game.Bob;
        var you = game.Alice;
        var newController = seats == 4 ? game.Carol : you;
        game.Place(you, "Michiko Konda, Truth Seeker");
        var dealer = (Permanent)game.Place(owner, "Grizzly Bears");
        game.Place(owner, "Forest");
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        using (game.Game.EnterScope())
        {
            DamageFunnel.Deal(you, 2, dealer, combat: true);
            dealer.ChangeController(newController);
        }
        await game.ResolveAsync();

        Assert.Same(owner, Assert.Single(sacrifices).SacrificingPlayer);
        Assert.Same(newController, dealer.Controller);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OverlappingKindsTakeAsManyPermanentsAsPossible(int seats, bool onlyOne)
    {
        using var game = Table(seats);
        var firstLists = new List<object[]>();
        foreach (var player in game.Players.Skip(1))
        {
            var memnite = game.Place(player, "Memnite");
            if (!onlyOne) game.Place(player, "Mind Stone");

            // An answer outside the offer must fall back to a legal one.
            game.Script(player).QueueChoice(options =>
            {
                firstLists.Add(options.ToArray());
                return [memnite];
            });
            if (!onlyOne)
                game.Script(player).QueueChoice(_ => [memnite]);
        }

        var effect = Assert.IsType<EffectDef.PlayerSacrifices>(new PlayerSacrificesRow().Read(
            new Phrase("each opponent sacrifices an artifact and a creature of their choice"), Grammar.Engine.Start(null)));
        foreach (var player in game.Players.Skip(1))
            Assert.Equal(player.Zones.Battlefield.CardsView.OfType<Permanent>().Sum(SacrificeTradePolicy.CostOfGivingUp),
                SacrificeWorth.Loss(effect, player));
        var definition = CardDefinition.Instant("Overlapping kinds", "{0}").Spell(_ => { }, effect).Build();
        var spell = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((seats - 1) * (onlyOne ? 1 : 2), sacrifices.Count);
        Assert.Equal(seats - 1, firstLists.Count);
        Assert.All(firstLists, options =>
            Assert.Equal(onlyOne ? "Memnite" : "Mind Stone", Assert.IsAssignableFrom<ICard>(Assert.Single(options)).Name));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsWaitUntilTheValuableEdictVictimIsLegal(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Swamp");
        var protection = game.Place(game.Bob, "Leyline of Sanctity");
        game.Place(game.Bob, "Colossal Dreadmaw");
        if (seats == 4) Token(game, game.Carol);
        var edict = game.Place(you, "Cruel Edict", ZoneType.Hand);
        var agent = Bot(game, client);

        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(protection, ZoneType.Graveyard);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(edict, cast.Card);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Same(game.Bob, Assert.Single(sacrifices).SacrificingPlayer);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsTradeAnUndyingCreatureForAToken(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Swamp");
        game.Place(you, "Young Wolf");
        Token(game, game.Bob);
        var marauder = game.Place(you, "Fleshbag Marauder", ZoneType.Hand);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(marauder, cast.Card);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsSaveVerdictForMoreThanATokenAndOneLife(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Swamp");
        Token(game, game.Bob);
        var verdict = game.Place(you, "Geth's Verdict", ZoneType.Hand);

        Assert.IsNotType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, verdict.Zone);

        game.Bob.SetLifeTotal(1);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(verdict, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.True(game.Bob.HasLost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATeammatesCreatureDoesNotMakeATargetedEdictWorthCasting(bool client)
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = Table(4, teams);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Swamp");
        game.Place(game.Bob, "Colossal Dreadmaw");
        Token(game, game.Carol);
        game.Place(you, "Cruel Edict", ZoneType.Hand);

        Assert.IsNotType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
    }

    [Fact]
    public void EdictValuationKeepsItsAllocationBudget()
    {
        using var game = Table(4);
        foreach (var player in game.Players.Skip(1))
            for (var i = 0; i < 100; i++) game.Place(player, "Grizzly Bears");
        var you = game.Alice;
        var edict = game.Place(you, "Cruel Edict", ZoneType.Hand);
        var other = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var context = game.Context(you);
        var policy = new HoldLosingSacrifice();

        AllocationMeasurement.MeasureBytes(() => Evaluate(edict)).AtMost(114120);
        AllocationMeasurement.MeasureBytes(() => Evaluate(other)).AtMost(0);

        void Evaluate(ICard card)
        {
            var question = new CastHoldQuestion(context, you, card, null);
            policy.Holds(ref question);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsPlaySleeperWithoutKickerOnAnEmptyBoard(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Plains", 3);
        Mana(game, "Swamp", 3);
        var sleeper = game.Place(you, "Benalish Sleeper", ZoneType.Hand);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(sleeper, cast.Card);
        Assert.Empty(cast.AdditionalCosts ?? []);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsKickSleeperToTakeAValuableCreature(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        Mana(game, "Plains", 3);
        Mana(game, "Swamp", 3);
        var sleeper = game.Place(you, "Benalish Sleeper", ZoneType.Hand);
        var victim = game.Place(game.Bob, "Colossal Dreadmaw");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game, client).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(sleeper, cast.Card);
        Assert.Single(cast.AdditionalCosts ?? []);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsAccountForObliteratorBeforeAttacking(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var attacker = (Permanent)game.Place(you, "Hollowhenge Beast");
        game.Place(game.Bob, "Phyrexian Obliterator");
        Mana(game, "Mountain");
        var agent = Bot(game, client);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var request = new AttackRequest(you, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var attack = await agent.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);
        Assert.DoesNotContain(attack.Attackers, declaration => declaration.DefendingPlayerOrPlaneswalker == game.Bob);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsAcceptObliteratorsPriceWhenTheAttackWins(bool client)
    {
        using var game = Table(2);
        var you = game.Alice;
        game.Bob.SetLifeTotal(1);
        var attacker = (Permanent)game.Place(you, "Hollowhenge Beast");
        var flyer = (Permanent)game.Place(you, "Air Elemental");
        game.Place(game.Bob, "Phyrexian Obliterator");
        Mana(game, "Mountain");
        var agent = Bot(game, client);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var request = new AttackRequest(you, [attacker, flyer], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var attack = await agent.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);
        Assert.Contains(attack.Attackers, declaration => declaration.Attacker == flyer);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsAccountForObliteratorBeforeBlocking(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var blocker = (Permanent)game.Place(you, "Hollowhenge Beast");
        var obliterator = (Permanent)game.Place(game.Bob, "Phyrexian Obliterator");
        Mana(game, "Mountain");
        var agent = Bot(game, client);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        LiveAttack.Declare(game.Bob, you, obliterator);
        var block = await agent.DeclareBlockersAsync(game.Context(you), [obliterator], [blocker]);
        Assert.Empty(block.Blockers);

        you.SetLifeTotal(5);
        var lifesaving = await agent.DeclareBlockersAsync(game.Context(you), [obliterator], [blocker]);
        Assert.Same(blocker, Assert.Single(lifesaving.Blockers).Blocker);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsBurnTheSafeCreatureInsteadOfObliterator(bool client, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var obliterator = (Permanent)game.Place(game.Bob, "Phyrexian Obliterator");
        obliterator.MarkDamage(1);
        Mana(game, "Mountain");
        var burn = game.Place(you, "Flame Slash", ZoneType.Hand);
        var agent = Bot(game, client);
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        var bears = game.Place(game.Bob, "Grizzly Bears");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(burn, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        Assert.Equal(ZoneType.Battlefield, obliterator.Zone);
        Assert.Equal(1, obliterator.MarkedDamage);
    }

    // CR 510.2, 603.3. A 1/1 trades for the attacker under Death Pits, even at the price of one land.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsCountDestructionAfterDamageWhenWeighingASacrifice(bool client, int seats)
    {
        foreach (var name in new[] { "Hollowhenge Beast", "Phyrexian Obliterator" })
        {
            using var game = Table(seats);
            var blocker = (Permanent)game.Place(game.Alice, "Eager Cadet");
            game.Place(game.Alice, "Forest");
            var attacker = (Permanent)game.Place(game.Bob, name);
            var agent = Bot(game, client);
            game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
            LiveAttack.Declare(game.Bob, game.Alice, attacker);

            var ordinary = await agent.DeclareBlockersAsync(game.Context(game.Alice), [attacker], [blocker]);
            Assert.Empty(ordinary.Blockers);

            game.Place(game.Bob, "Death Pits of Rath");
            var trade = await agent.DeclareBlockersAsync(game.Context(game.Alice), [attacker], [blocker]);
            Assert.Same(blocker, Assert.Single(trade.Blockers).Blocker);
        }
    }

    private static TestGame Table(int seats, ImmutableDictionary<int, int>? teams = null)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, seed: 617, playersGame: true, seatTeams: teams);
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent agent = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 617))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, agent);
        return agent;
    }

    private static void Mana(TestGame game, string name, int count = 6)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    private static void Token(TestGame game, Player player)
    {
        var model = (Permanent)game.Place(player, "Memnite", ZoneType.Exile);
        using var scope = game.Game.EnterScope();
        TokenFactory.CreateCopies(model, player, 1, game.Services.Zones);
    }
}
