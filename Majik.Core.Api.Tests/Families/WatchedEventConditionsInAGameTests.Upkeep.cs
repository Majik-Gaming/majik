using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEventConditionsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("First Response", 1)]
    [Validates("Feast on the Fallen", 1)]
    public async Task LastTurnRemembersWhoLostLifeEvenIfItWasRegained(int seats)
    {
        foreach (var kind in new[] { "none", "you", "opponent" })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var response = (Permanent)game.Place(you, "First Response");
            var feast = (Permanent)game.Place(you, "Feast on the Fallen");
            var creature = Bear(game, you);
            game.Script(you).QueueTargets([creature]);
            game.Script(opponent).QueuePriorityAt(StepStateType.End, _ =>
            {
                Assert.False(HasFired(game, response));
                Assert.False(HasFired(game, feast));
                if (kind != "none")
                {
                    var loses = kind == "you" ? you : opponent;
                    loses.LoseLife(1);
                    loses.GainLife(1);
                }
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(opponent, 2);
            Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.DoesNotContain(you.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
            await game.RunTurnAsync(opponent, 3);
            Assert.Equal(kind == "opponent" ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToArray();
            Assert.Equal(kind == "you" ? 1 : 0, tokens.Length);
            if (tokens.Length > 0)
            {
                var soldier = tokens[0];
                Assert.Contains(CardSubtype.Soldier, soldier.GetEffectiveSubtypes());
                Assert.Equal(1, soldier.GetEffectivePower());
                Assert.Equal(1, soldier.GetEffectiveToughness());
            }
            await game.RunTurnAsync(opponent, 4);
            Assert.Equal(kind == "opponent" ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(tokens.Length, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken));
        }
    }

    // Eldritch Moon release ruling: the Aura itself counts as one of the spells.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Call of the Full Moon", 1)]
    [Validates("Call of the Full Moon", 2)]
    [Validates("Call of the Full Moon", 3)]
    public async Task TheAuraCountsTwoCastsByOnePlayerAndCountsItself(int seats)
    {
        foreach (var sameCaster in new[] { true, false })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var bearer = Bear(game, you);
            var aura = (Permanent)game.Place(you, "Call of the Full Moon", ZoneType.Hand);
            var caster = sameCaster ? you : opponent;
            var spell = game.Place(caster, "Opt", ZoneType.Hand);
            game.Script(you).QueueTargets([bearer]);
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.AddMana(you, "{1}{R}");
                return new PriorityAction.CastSpell(aura, [bearer]);
            });
            game.Script(caster).QueuePriorityAt(StepStateType.End, _ =>
            {
                game.AddMana(caster, "{U}");
                return new PriorityAction.CastSpell(spell, []);
            });
            await game.RunTurnAsync(you, 2);
            Assert.Same(bearer, aura.Enchanted);
            Assert.Equal(5, bearer.GetEffectivePower());
            Assert.Equal(4, bearer.GetEffectiveToughness());
            Assert.True(bearer.HasEffectiveKeyword("Trample"));
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            await game.RunTurnAsync(opponent, 3);
            Assert.Equal(sameCaster ? ZoneType.Graveyard : ZoneType.Battlefield, aura.Zone);
            Assert.Equal(sameCaster ? 2 : 5, bearer.GetEffectivePower());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Ophiomancer", 1)]
    public async Task ThePrintedSnakeWatchesAnotherPlayersUpkeep(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Ophiomancer");
        game.SetTurn(game.Players[^1]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        var snake = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
        Assert.Contains(CardSubtype.Snake, snake.GetEffectiveSubtypes());
        Assert.True(snake.HasEffectiveKeyword("Deathtouch"));
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
        Assert.Same(game.Alice, source.Controller);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Curse of Chains")]
    [InlineData("Narcolepsy")]
    [Validates("Curse of Chains", 1)]
    [Validates("Curse of Chains", 2)]
    [Validates("Narcolepsy", 1)]
    [Validates("Narcolepsy", 2)]
    public async Task AurasTapTheirHostAcrossAnUpkeep(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var alreadyTapped in new[] { false, true })
        {
            using var game = Seats(seats);
            var opponent = game.Players[^1];
            var host = Bear(game, opponent);
            var neighbour = Bear(game, opponent);
            var aura = await CastAura(game, name, host, "{1}{U}");
            if (alreadyTapped) host.Tap();
            game.SetTurn(opponent);
            game.Script(opponent).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                Assert.Equal(name == "Curse of Chains" || !alreadyTapped, HasFired(game, aura));
                if (!alreadyTapped) game.Leave(aura, ZoneType.Exile);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.True(host.IsTapped);
            Assert.False(neighbour.IsTapped);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsChooseHostsForUpkeepAuras(int seats, bool shipped)
    {
        foreach (var (name, harmful) in new[] { ("Curse of Chains", true), ("Narcolepsy", true), ("Primal Cocoon", false) })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var aura = (Permanent)game.Place(you, name, ZoneType.Hand);
            var ally = Bear(game, you);
            Bear(game, opponent);
            var threat = game.Place(opponent, "Craw Wurm");
            game.SetTurn(you);
            game.Place(you, "Island");
            game.Place(you, "Forest");
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7591, strategy: "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);

            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(aura, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            Assert.Same(harmful ? threat : ally, aura.Enchanted);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Awakening", 1)]
    public async Task AllCreaturesAndLandsUntapDuringSomeoneElsesUpkeep(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Awakening");
        var boards = game.Players.Select(player => (Creature: Bear(game, player),
            Land: (Permanent)game.Place(player, "Forest"), Rock: (Permanent)game.Place(player, "Sol Ring"))).ToArray();
        foreach (var (creature, land, rock) in boards)
        {
            creature.Tap();
            land.Tap();
            rock.Tap();
        }
        game.SetTurn(game.Players[^1]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        foreach (var (creature, land, rock) in boards)
        {
            Assert.False(creature.IsTapped);
            Assert.False(land.IsTapped);
            Assert.True(rock.IsTapped);
        }
    }

    // CR 303.4m, 602.5b: "Activate only if enchanted creature is untapped" asks the creature, never the Aura that has the ability.
    [Theory]
    [InlineData("Krovikan Plague")]
    [InlineData("Veteran's Voice")]
    public void AnActivationConditionAboutTheEnchantedCreatureAsksThatCreature(string card)
    {
        const string words = "enchanted creature is untapped";
        var entity = EmbeddedCardRepository.Shared.GetByName(card)!;
        Assert.Contains("Activate only if " + words + ".", entity.OracleText, StringComparison.Ordinal);
        var condition = Assert.IsType<ConditionDef.SourceTapState>(
            ConditionPhrases.Condition(words, entity, asActivationRestriction: true));

        Assert.Equal(new ObjectFilter.AttachedToMatching(!ObjectFilter.Tapped), condition.AsFilter());

        using var game = Seats(2);
        var you = game.Alice;
        var aura = (Permanent)game.Place(you, "Pacifism");
        var host = Bear(game, you);
        aura.AttachAura(host);
        aura.Tap();
        Assert.True(condition.Holds(aura, you));
        aura.Untap();
        host.Tap();
        Assert.False(condition.Holds(aura, you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Dreampod Druid", 1)]
    public async Task AnAuraMustStillEnchantTheDruidAtResolution(int seats)
    {
        foreach (var remove in new[] { false, true })
        {
            using var game = Seats(seats);
            var druid = (Permanent)game.Place(game.Alice, "Dreampod Druid");
            var aura = await CastAura(game, "Curse of Chains", druid, "{1}{U}");
            var opponent = game.Players[^1];
            game.SetTurn(opponent);
            game.Script(opponent).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                Assert.True(HasFired(game, druid));
                if (remove) game.Leave(aura, ZoneType.Exile);
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
            var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToArray();
            Assert.Equal(remove ? 0 : 1, tokens.Length);
            if (!remove) Assert.Contains(CardSubtype.Saproling, tokens[0].GetEffectiveSubtypes());
        }
    }

    // Ephara's release ruling: the prior turn may belong to any player (CR 500.1, 603.4).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Ephara, God of the Polis", 3)]
    public async Task EpharaRemembersAVisitorThatLeftBeforeTheUpkeep(int seats)
    {
        foreach (var visits in new[] { false, true })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var ephara = (Permanent)game.Place(you, "Ephara, God of the Polis");
            var visitor = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                if (!visits) return PriorityAction.Pass;
                game.AddMana(you, "{1}{G}");
                return new PriorityAction.CastSpell(visitor, []);
            });
            game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
            {
                if (visits)
                {
                    Assert.Equal(ZoneType.Battlefield, visitor.Zone);
                    game.Leave(visitor, ZoneType.Exile);
                }
                return PriorityAction.Pass;
            });
            Assert.False(ephara.IsEffectivelyCreature());
            await game.RunTurnAsync(you, 2);
            var before = you.Zones.Hand.Count;
            await game.RunTurnAsync(opponent, 3);
            Assert.Equal(before + (visits ? 1 : 0), you.Zones.Hand.Count);
        }
    }

    // The Conspiracy: Take the Crown ruling includes creatures that arrive after the ability has resolved (CR 611.2c).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Keeper of Keys", 1)]
    [Validates("Keeper of Keys", 2)]
    public async Task KeeperMakesLaterArrivalsUnblockableOnItsControllersTurn(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var keeper = (Permanent)game.Place(you, "Keeper of Keys", ZoneType.Hand);
        await Enter(game, you, keeper);
        Assert.Same(you, game.Game.Monarch);
        var blocker = Bear(game, opponent);
        game.SetTurn(opponent);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.True(BlockLegality.CanBlock(blocker, keeper, out _));
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);
        var late = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        await Enter(game, you, late);
        Assert.False(BlockLegality.CanBlock(blocker, keeper, out _));
        Assert.False(BlockLegality.CanBlock(blocker, late, out _));
        Assert.True(BlockLegality.CanBlock(keeper, blocker, out _));
    }

    private static async Task<Permanent> CastAura(TestGame game, string name, Permanent host, string mana)
    {
        game.SetTurn(game.Alice);
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets([host]);
        Assert.True(await game.CastAsync(game.Alice, aura), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Same(host, aura.Enchanted);
        return aura;
    }
}
