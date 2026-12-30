using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DamageAndUpkeepTriggersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BellowingAegisaurRewardsEachOtherCreatureOnceForTwoSimultaneousHits(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var source = PlaceGenerated(game, game.Alice, "Bellowing Aegisaur");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var anotherAlly = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(first, source), new(second, source)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, ally.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, anotherAlly.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeparateCombatDamageStepsTriggerSeparately(int seats)
    {
        using var game = NewTable(seats);
        var source = PlaceGenerated(game, game.Alice, "Fungusaur");
        var foe = game.Players[^1];
        var first = (Permanent)game.Place(foe, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture first-striker", "", 1, 6).WithKeyword("First strike").Build(), foe));
        var second = TriggerEventGame.Creature(game, foe);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(first, source), new(second, source)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, firings.Count(firing => firing.Ability.Source == source));
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ZeroAndPreventedDamageDoNotTrigger()
    {
        using var game = NewTable(4);
        var source = PlaceGenerated(game, game.Alice, "Dromad Purebred");
        var dealer = TriggerEventGame.Creature(game, game.Bob);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        DamageFunnel.Deal(source, 0, dealer);
        game.Services.Replacements.Register(new PreventAllDamageToCreatureShield(source));
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", source);
        await game.ResolveAsync();

        Assert.DoesNotContain(firings, firing => firing.Ability.Source == source);
        Assert.Equal(0, source.MarkedDamage);
    }

    [Fact]
    public async Task ACounterWaitingOnTheStackCannotChangeTheReturnedCreature()
    {
        using var game = NewTable(4);
        var source = PlaceGenerated(game, game.Alice, "Fungusaur");
        var original = source.Ref;
        var dealer = TriggerEventGame.Creature(game, game.Bob);
        DamageFunnel.Deal(source, 1, dealer);
        Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(),
            firing => firing.Source == source);
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        await game.ResolveAsync();

        Assert.NotEqual(original, source.Ref);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task HighPriestTargetsAtAnnouncementAndAsksWhetherToDestroyOnResolution(int seats, bool accepts)
    {
        using var game = NewTable(seats);
        var source = PlaceGenerated(game, game.Alice, "High Priest of Penance");
        var foe = game.Players[^1];
        var target = TriggerEventGame.Creature(game, foe);
        game.Place(foe, "Forest");
        var targetAsked = false;
        game.Script(game.Alice).QueueTargetChoice(prompt =>
        {
            Assert.Empty(game.Script(game.Alice).YesNoAsked);
            Assert.Contains(target, prompt.LegalCandidates);
            Assert.DoesNotContain(prompt.LegalCandidates.OfType<Permanent>(), candidate => candidate.Name == "Forest");
            targetAsked = true;
            return [target];
        });
        game.Script(game.Alice).QueueYesNo(accepts);
        await ScenarioKit.Cast(game, foe, "Shock", "R", source);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.True(targetAsked);
        Assert.Single(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(accepts ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
    }

    [Fact]
    public async Task HighPriestHasNoOptionalQuestionWhenEverySurvivingPermanentIsALand()
    {
        using var game = NewTable(4);
        var source = PlaceGenerated(game, game.Alice, "High Priest of Penance");
        foreach (var seat in game.Players) game.Place(seat, "Forest");

        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", source);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.All(game.Players, seat => Assert.Equal("Forest", Assert.Single(seat.Zones.Battlefield.CardsView).Name));
    }

    [Fact]
    public async Task LethalDamageStillLetsTheLastKnownSourceDealDamageWithLifelink()
    {
        using var game = NewTable(4);
        var sourceDef = DefinitionOf("Sun-Crowned Hunters");
        var frame = Assert.Single(sourceDef.Faces[0].Abilities.OfType<TriggeredAbilityDef>());
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Hunter", "", 5, 4).WithKeyword("Lifelink").WithAbility(frame).Build(), game.Alice));
        var foe = game.Players[^1];
        var before = game.Alice.LifeTotal;
        var foeLife = foe.LifeTotal;
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([foe]);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Flame Slash", "R", source);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(3, Assert.Single(damage, hit => hit.SourceCard == source && hit.TargetPlayer == foe).Amount);
        Assert.Equal(foeLife - 3, foe.LifeTotal);
        Assert.Equal(before + 3, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task LethalDamageToPolyraptorStillMakesTwoCopiesWithDoublingSeason()
    {
        using var game = NewTable(4);
        var source = PlaceGenerated(game, game.Alice, "Polyraptor");
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var dealer = TriggerEventGame.Creature(game, game.Bob);

        DamageFunnel.Deal(source, 5, dealer);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        var copies = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken).ToArray();
        Assert.Equal(2, copies.Length);
        Assert.All(copies, copy => Assert.Equal(("Polyraptor", 5, 5),
            (copy.GetEffectiveName(), copy.GetEffectivePower(), copy.GetEffectiveToughness())));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HowlingGolemDrawsOnceForEveryPlayerWhenItBlocksTwoAttackers(int seats)
    {
        using var game = NewTable(seats);
        var source = PlaceGenerated(game, game.Alice, "Howling Golem");
        var gameRow = new AttacksOrBlocksSelfEventGame();
        var drawn = game.Record<CardDrawnEvent>();

        await gameRow.CauseHalf(1, game, game.Alice, source, gameRow.Heads[0], () =>
        {
            var before = drawn.Count;
            return _ => Assert.Equal(game.Players.Select(seat => seat.Id).Order(),
                drawn.Skip(before).Select(draw => draw.Player.Id).Order());
        });

        Assert.Single(drawn, draw => draw.Player == game.Alice);
        Assert.Equal(2, drawn.Count(draw => draw.Player == game.Players[^1]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachUpkeepPaysTheControllerAndUsesTheActivePlayerAsThePrintedRecipient(int seats)
    {
        using var game = NewTable(seats);
        var force = PlaceGenerated(game, game.Alice, "Celestial Force");
        var tablet = PlaceGenerated(game, game.Alice, "Copper Tablet");
        var damage = game.Record<DamageDealtEvent>();
        var startLife = game.Alice.LifeTotal;

        foreach (var seat in game.Players)
        {
            game.SetTurn(seat);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }

        Assert.Equal(startLife + seats * 3 - 1, game.Alice.LifeTotal);
        Assert.Equal(game.Players.ToArray(), damage.Where(hit => hit.SourceCard == tablet).Select(hit => hit.TargetPlayer));
        Assert.True(force.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task APlayersExtraTurnHasItsOwnUpkeep()
    {
        using var game = NewTable(4);
        PlaceGenerated(game, game.Alice, "Celestial Force");
        var tablet = PlaceGenerated(game, game.Alice, "Copper Tablet");
        var damage = game.Record<DamageDealtEvent>();
        var before = game.Alice.LifeTotal;
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Bob);

        await game.PlayFromStartAsync(game.Bob, turns: 2);

        Assert.Equal(before + 6, game.Alice.LifeTotal);
        Assert.Equal(new[] { game.Bob, game.Bob }, damage.Where(hit => hit.SourceCard == tablet).Select(hit => hit.TargetPlayer));
    }

    [Theory]
    [InlineData("Whenever this creature is dealt damage, draw that many cards.")]
    [InlineData("Whenever this creature attacks or blocks, this creature deals 1 damage to defending player.")]
    [InlineData("At the beginning of each upkeep, you gain 3 life and then enchant a card in your hand.")]
    public void UnsupportedEventInputsAndTrailingInstructionsStayRefused(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _));


    [Fact]
    public void TheThreeEventsAgreeWithTheInstructionFixtures()
    {
        var differences = new List<string>();
        foreach (var (at, then, head, words) in TriggerProductGame.Candidates())
        {
            if (at is not (DamageReceivedSelfEventGame or AttacksOrBlocksSelfEventGame or EachStepEventGame)
                || head == EachStepEventGame.Combat) continue;
            var admitted = TriggerProductGame.Allowed(head, words);
            var exclusion = then.Excludes(at, head, words) ?? then.ExcludedByEvent(at, head, words);
            if (admitted == (exclusion is null)) continue;
            differences.Add($"{at.Id}/{then.Id}: {head}, {words}: {exclusion ?? "no exclusion"}");
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }


    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(4, 1, true)]
    [InlineData(4, 1, false)]
    public async Task CopterCanLootAfterCrewAndEitherDeclaration(int seats, int half, bool accepts)
    {
        using var game = NewTable(seats);
        var source = PlaceGenerated(game, game.Alice, "Smuggler's Copter");
        var events = new AttacksOrBlocksSelfEventGame();
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueYesNo(accepts);

        await events.CauseHalf(half, game, game.Alice, source, events.Heads[0], () =>
        {
            var before = draws.Count;
            return _ =>
            {
                Assert.Equal(accepts ? 1 : 0, draws.Skip(before).Count(draw => draw.Player == game.Alice));
                Assert.Equal(accepts ? 1 : 0, discards.Count(discard => discard.Player == game.Alice));
            };
        });
    }

    [Fact]
    public async Task EnteringAttackingDoesNotTriggerHowlingGolem()
    {
        using var game = NewTable(4);
        var declared = TriggerEventGame.Creature(game, game.Alice);
        declared.ClearSummoningSickness();
        var source = (Permanent)game.Place(game.Alice,
            DefinitionBuild.Build(DefinitionOf("Howling Golem"), game.Alice), ZoneType.Hand);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using (game.Game.EnterScope())
            LiveAttack.Declare(game.Alice, game.Bob, declared);
        game.PushSpell(game.Alice, new Instant("Fixture combat entry", "{0}"),
            Effect.WithContext("Put a creature onto the battlefield attacking", async context =>
                await EntersAttacking.PutAsync(context, source,
                    () => game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice),
                    defender: game.Bob)));

        await game.ResolveAsync();

        Assert.Contains(source, CombatStatus.Of(game.Alice)!.AttackingCreatures());
        Assert.DoesNotContain(firings, fired => fired.Ability.Source == source);
    }

    [Fact]
    public async Task TheDamagedCreaturesControllerRemainsTheTriggersController()
    {
        using var game = NewTable(4);
        var source = PlaceGenerated(game, game.Alice, "Dromad Purebred");
        var dealer = TriggerEventGame.Creature(game, game.Bob);
        source.ChangeController(game.Carol);
        var before = game.Players.Select(seat => seat.LifeTotal).ToArray();
        DamageFunnel.Deal(source, 1, dealer);
        source.ChangeController(game.Players[^1]);

        await game.ResolveAsync();

        Assert.Equal(before.Select((life, index) => index == 2 ? life + 1 : life),
            game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    public async Task BothBotsPreferARewardingSafeBlockAndDoNotCountLethalDamage()
    {
        using var game = NewTable(4);
        var plain = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture blocker", "", 1, 5).Build(), game.Alice));
        var rewarded = PlaceGenerated(game, game.Alice, "Dromad Purebred");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var lethal = (Permanent)game.Place(game.Bob, "Craw Wurm");

        Assert.Equal(0, DamageReceivedWorth.OfSafeBlock(plain, attacker));
        Assert.Equal(0.5, DamageReceivedWorth.OfSafeBlock(rewarded, attacker));
        Assert.Equal(0, DamageReceivedWorth.OfSafeBlock(rewarded, lethal));
        var plan = HeuristicBotAgent.ProposeBlocks(game.Context(game.Alice), [attacker], [plain, rewarded]);
        Assert.Same(rewarded, Assert.Single(plan.Blockers).Blocker);
        var clientBot = new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 39, Strategy: "heuristic"));
        var clientPlan = await clientBot.DeclareBlockersAsync(game.Context(game.Alice), [attacker], [plain, rewarded]);
        Assert.Same(rewarded, Assert.Single(clientPlan.Blockers).Blocker);
    }

    [Fact]
    public async Task APlayerChoosesTheirOwnDiscardDuringTheirUpkeep()
    {
        using var game = NewTable(4);
        const string head = EachStepEventGame.EachPlayersUpkeep;
        var frame = TriggerProductGame.Frame(head, "that player discards a card");
        game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture upkeep", "")
            .WithAbility(frame).Build(), game.Alice));
        var active = game.Players[^1];
        var retains = game.Place(active, "Forest", ZoneType.Hand);
        var discarded = game.Place(active, "Island", ZoneType.Hand);
        var ownersCard = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        game.Script(active).QueueFromHand(discarded);
        game.SetTurn(active);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Hand, retains.Zone);
        Assert.Equal(ZoneType.Hand, ownersCard.Zone);
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
    }

    [Fact]
    public async Task ReleasedTriggersCanPlayInASeededFourBotGame()
    {
        const int seed = 472;
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, index % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + index, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }
        var creatures = new[]
        {
            game.Place(game.Alice, "Celestial Force"),
            game.Place(game.Bob, "Howling Golem"),
            game.Place(game.Carol, "Fungusaur"),
        };
        game.Place(game.Players[^1], "Grizzly Bears");
        game.Place(game.Players[^1], "Hill Giant");
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.True(result.TurnsPlayed >= 4);
        Assert.Contains(firings, firing => firing.Ability.Source == creatures[0]);
    }

    [Fact]
    public void AOneLifeCasterHoldsAPermanentWithMandatoryUpkeepDamage()
    {
        using var game = NewTable(4);
        var card = game.Place(game.Alice, DefinitionBuild.Build(DefinitionOf("Copper Tablet"), game.Alice), ZoneType.Hand);
        Assert.False(LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, card, definition: null, free: false));
        game.Alice.LoseLife(game.Alice.LifeTotal - 1);
        Assert.True(LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, card, definition: null, free: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreePingCanGrowAFungusaurThatWillSurvive(bool fatal)
    {
        using var game = NewTable(2);
        game.SetTurn(game.Alice);
        var pinger = (Permanent)game.Place(game.Alice, "Prodigal Sorcerer");
        pinger.ClearSummoningSickness();
        var fungus = PlaceGenerated(game, game.Alice, "Fungusaur");
        if (fatal) fungus.MarkDamage(fungus.GetEffectiveToughness() - 1);
        var ping = Assert.Single(pinger.Abilities.OfType<ActivatedAbility>());
        var action = new PriorityAction.ActivateAbility(ping, []);
        var target = TargetedDamageActivationPolicy.AimOf(action, game.Context(game.Alice));
        Assert.Same(fatal ? (object)game.Bob : fungus, target);

        Assert.True(await game.ActivateAsync(game.Alice, ping, target!));
        await game.ResolveAsync();

        Assert.Equal(fatal ? 0 : 1, fungus.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(fungus.IsPresentOnBattlefield);
    }

    private static TestGame NewTable(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static CardDefinition DefinitionOf(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        return Assert.IsType<GeneratedCard>(DefinitionGenerator.GenerateReplacing(card).Card).Definition;
    }

    private static Permanent PlaceGenerated(TestGame game, Player you, string name) =>
        (Permanent)game.Place(you, DefinitionBuild.Build(DefinitionOf(name), you));
}
