using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Seeded four-seat games check when the bots spend counter and combat prevention abilities.")]
public sealed class ActivatedInteractionGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DaringApprenticePaysBeforeItCounters(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var row = EmbeddedCardRepository.Shared.GetByName("Daring Apprentice")!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(generated.Card.Definition, game.Alice));
        source.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, card, "1G");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), spell));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Stack, card.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    internal static async Task CounteredSpellReachesExile()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        game.Place(game.Alice, "Rest in Peace");
        var source = (Permanent)game.Place(game.Alice, "Daring Apprentice");
        source.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, card, "1G");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), spell));
        Assert.Equal(ZoneType.Exile, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public static async Task FogCoversCombatUntilCleanup()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var frog = (Permanent)game.Place(you, "Spore Frog");
        var kami = (Permanent)game.Place(you, "Kami of False Hope");
        var attacker = (Permanent)game.Place(opponent, "Hill Giant");
        var unblocked = (Permanent)game.Place(opponent, "Grizzly Bears");
        var blocker = (Permanent)game.Place(you, "Elite Vanguard");
        var dealer = (Permanent)game.Place(opponent, "Ornithopter");
        game.Place(opponent, "Forest", ZoneType.Library);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        foreach (var source in new[] { frog, kami })
            game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
                new PriorityAction.ActivateAbility(Assert.Single(source.Abilities.OfType<IActivatedAbility>()), []));
        for (var combat = 0; combat < 2; combat++)
        {
            game.Script(opponent).QueueAttackers(new CombatPlan([new(attacker, you), new(unblocked, you)]));
            game.Script(you).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        }

        var bus = game.Services.Replacements;
        var combats = 0;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            attacker.Untap();
            unblocked.Untap();
            if (++combats == 1)
                Assert.Equal(2, DamageFunnel.Deal(you, 2, dealer, bus: bus));
            else
            {
                bus.RegisterSuppressor(new DamageCantBePreventedThisTurn());
                Assert.Equal(2, DamageFunnel.Deal(you, 2, dealer, combat: true, bus: bus));
            }
        });
        var life = you.LifeTotal;
        var combatDamage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(opponent);

        Assert.DoesNotContain(combatDamage, hit => hit.Source == attacker || hit.Source == unblocked || hit.Source == blocker);
        Assert.Equal(2, combats);
        Assert.Equal(life - 4, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        Assert.Equal(0, attacker.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, frog.Zone);
        Assert.Equal(ZoneType.Graveyard, kami.Zone);
        using var scope = game.Game.EnterScope();
        Assert.Equal(2, DamageFunnel.Deal(you, 2, dealer, combat: true, bus: bus));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprenticeStillPaysWhenTheSpellCannotBeCounteredOrIsGone(bool goneBeforeResolution)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var source = (Permanent)game.Place(game.Alice, "Daring Apprentice");
        source.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        var name = goneBeforeResolution ? "Grizzly Bears" : "Carnage Tyrant";
        var card = game.Place(game.Bob, name, ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, card, goneBeforeResolution ? "1G" : "4GG");
        var countered = game.Record<SpellCounteredEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), spell));
        if (goneBeforeResolution) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(goneBeforeResolution ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
        Assert.Equal(goneBeforeResolution ? 1 : 0, countered.Count(e => e.CounteredSpell == spell));
    }

    [Fact]
    public async Task ArsonistCanNameTheLandThatPaysItsPrice()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Keldon Arsonist");
        var chosenLand = (Permanent)game.Place(you, "Forest");
        var secondLand = (Permanent)game.Place(you, "Mountain");
        var keep = game.Place(game.Bob, "Forest");
        game.AddMana(you, "1");
        game.Script(you).QueueChoice(_ => [chosenLand, secondLand]);

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), chosenLand));
        Assert.Equal(ZoneType.Graveyard, chosenLand.Zone);
        Assert.Equal(ZoneType.Graveyard, secondLand.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, keep.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSaveAFrogForAnAttackThatMatters(bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var frog = (Permanent)game.Place(you, "Spore Frog");
        var attacker = (Permanent)game.Place(foe, "Grizzly Bears");
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, you, attacker);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        LiveAttack.NoBlocks(foe);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        you.LifeTotal = 2;
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(frog, action.Ability.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseOneTargetedShieldOnlyAfterBlocks(bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        for (var copy = 0; copy < 3; copy++)
        {
            game.Place(you, "Fend Off", ZoneType.Hand);
            game.Place(foe, "Fend Off", ZoneType.Hand);
        }
        game.AddMana(you, "3WWW");
        var biggest = (Permanent)game.Place(foe, "Hill Giant");
        var other = (Permanent)game.Place(foe, "Grizzly Bears");
        you.LifeTotal = 4;
        var bot = clientBot ? (IPlayerAgent)BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, you, biggest, other);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        LiveAttack.NoBlocks(foe);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal("Fend Off", cast.Card.Name);
        var spell = (Card)cast.Card;
        var request = new TargetRequest("target creature", 1, 1, [other, biggest])
            { Effect = spell.Definition!.Faces[0].Spell!.Effect };
        var targets = await bot.ChooseTargetsAsync(game.Context(you), request);
        Assert.Same(biggest, Assert.Single(targets));
        Assert.True(await game.CastAsync(you, spell, [.. targets]));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, DamageFunnel.Deal(you, 3, biggest, combat: true));
        Assert.Equal(2, DamageFunnel.Deal(you, 2, other, combat: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPreventTheTwentyFirstPointOfCommanderDamage(bool clientBot)
    {
        var defender = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        var rival = new TestSeat(Commanders: ["Hope of Ghirapur"]);
        using var game = new TestGame(defender, defender, defender, format: GameFormat.Commander, dave: rival);
        var you = game.Alice;
        var foe = game.Players[^1];
        var frog = game.Place(you, "Spore Frog");
        var commander = (Permanent)game.Place(foe, game.CommandersOf(foe)[0]);
        using var scope = game.Game.EnterScope();
        Assert.Equal(20, DamageFunnel.Deal(you, 20, commander, combat: true, bus: game.Services.Replacements));
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(20, game.Game.Commanders.CombatDamageDealt(commander.Ref.CardId, you.Id));
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        LiveAttack.Declare(foe, you, commander);
        LiveAttack.NoBlocks(foe);
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(frog, action.Ability.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsIgnoreTheirOwnAndUncounterableSpells(bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var apprentice = (Permanent)game.Place(you, "Daring Apprentice");
        apprentice.ClearSummoningSickness();
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(foe);
        var tyrant = game.Place(foe, "Carnage Tyrant", ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, foe, tyrant, "4GG");
        var own = game.Place(you, "Dark Ritual", ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, you, own, "B");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        var threat = game.Place(foe, "Shivan Dragon", ZoneType.Hand);
        threat.AddAbility(new KeywordAbility("Flash", threat, foe));
        await CannotBeCounteredGames.Cast(game, foe, threat, "4RR");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(apprentice, action.Ability.Source);
    }

    [Theory]
    [InlineData("Daring Apprentice")]
    [InlineData("Warning")]
    [InlineData("Kami of False Hope")]
    [InlineData("Spore Frog")]
    public async Task TheNewAbilitiesMatterInASeededFourBotGame(string sourceName)
    {
        const int seed = 53;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var defender = game.Alice;
        var opponent = game.Bob;
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0 ? BotSeat.Create(player, "Midrange", seed: seed + i) : new HeuristicBotAgent());
        }

        defender.LifeTotal = 3;
        var preventDamage = sourceName != "Daring Apprentice";
        var spellShield = sourceName == "Warning";
        var source = game.Place(defender, sourceName, spellShield ? ZoneType.Hand : ZoneType.Battlefield);
        var dragon = game.Place(opponent, "Shivan Dragon", preventDamage ? ZoneType.Battlefield : ZoneType.Hand);
        if (preventDamage)
        {
            // Give the attacker a reason to attack the fog holder first at a four-seat table.
            for (var i = 0; i < 8; i++) game.Place(defender, "Island");
            if (spellShield)
            {
                for (var i = 0; i < 2; i++) game.Place(defender, sourceName, ZoneType.Hand);
                for (var i = 0; i < 3; i++) game.Place(opponent, sourceName, ZoneType.Hand);
                game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
                {
                    if (step.StepType != StepStateType.DeclareBlockers) return;
                    // CR 104.5 and 800.4a. The fixture supplies mana only to seats still playing.
                    if (!defender.HasLost) game.AddMana(defender, "WWW");
                    if (!opponent.HasLost) game.AddMana(opponent, "WWW");
                });
            }
        }
        else
            for (var i = 0; i < 6; i++) game.Place(opponent, "Mountain");
        var activations = game.Record<AbilityActivatedEvent>();
        var counters = game.Record<SpellCounteredEvent>();
        var casts = game.Record<SpellCastEvent>();

        var result = await game.PlayOnAsync(opponent, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        if (spellShield) Assert.Contains(casts, cast => cast.Spell.Card.Name == sourceName && cast.Spell.Controller == defender);
        else Assert.Single(activations, activation => activation.Ability.Source == source);
        if (!preventDamage) Assert.Single(counters, counter => counter.CounteredSpell.Card == dragon);
    }

    [Fact]
    public async Task ApprenticeCountersACopyWithoutCounteringTheOriginal()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Bob;
        var source = (Permanent)game.Place(you, "Daring Apprentice");
        source.ClearSummoningSickness();
        game.SetTurn(foe);
        var shock = await CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Shock", ZoneType.Hand), "R", you);
        await ScenarioKit.Cast(game, foe, "Twincast", "UU", shock);
        game.Script(foe).QueueTargets([you]);
        await CounterAbilityGame.ResolveTop(game);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        var events = game.Record<SpellCounteredEvent>();
        var life = you.LifeTotal;

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), copy));
        await game.ResolveAsync();

        Assert.Same(copy, Assert.Single(events).CounteredSpell);
        Assert.Equal(life - 2, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task GuildmageCountersAnActivationAfterThePriceWasPaid()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Bob;
        var guildmage = (Permanent)game.Place(you, "Azorius Guildmage");
        var apprentice = (Permanent)game.Place(foe, "Daring Apprentice");
        apprentice.ClearSummoningSickness();
        var card = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, you, card, "1G");
        Assert.True(await game.ActivateAsync(foe, Assert.Single(apprentice.Abilities.OfType<IActivatedAbility>()), spell));
        var activation = Assert.IsType<StackEntry>(game.Services.Stack.TargetableOnStack()[^1]);
        Assert.Equal(ZoneType.Graveyard, apprentice.Zone);
        var counter = Assert.Single(guildmage.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.CounterSpell });
        game.AddMana(you, "2U");

        Assert.True(await game.ActivateAsync(you, counter, activation));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(ZoneType.Graveyard, apprentice.Zone);
        Assert.Equal(0, you.ManaPool.Total);
    }

    [Theory]
    [InlineData("{T}: Counter target spell unless its controller pays {1}.")]
    [InlineData("{T}: Counter target activated ability from a creature.")]
    [InlineData("Sacrifice this creature: Prevent all combat damage that would be dealt this turn, then draw a card.")]
    [InlineData("{1}, Sacrifice two lands: Destroy target land if you control a Wizard.")]
    public void UnsupportedRidersStayUnread(string words)
    {
        var fixture = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = words };
        Assert.Null(new SimpleActivationFamily().Read(fixture, words));
        Assert.Null(new TargetedRemovalActivationFamily().Read(fixture, words));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryTriggersUseTheSharedInstructions(int seats)
    {
        using (var counter = EnteredThisTurnInAGameTests.NewGame(seats))
            await TriggerProductGame.Play(counter, counter.Alice, counter.Alice, new SelfEntryEventGame(),
                "When this creature enters", new CounterStackInstructionGame(), "counter target spell");
        using var fog = EnteredThisTurnInAGameTests.NewGame(seats);
        await TriggerProductGame.Play(fog, fog.Alice, fog.Alice, new SelfEntryEventGame(),
            "When this creature enters", new PreventCombatDamageInstructionGame(), InteractionInstructionGame.Fog);
    }

    [Fact]
    public async Task CatapultMasterCanTapAndTargetANewSoldier()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var source = (Permanent)await game.EnterAsync(you, "Catapult Master");
        var payment = new List<Permanent> { source };
        for (var count = 0; count < 4; count++)
            payment.Add((Permanent)await game.EnterAsync(you, "Yotian Soldier"));
        var target = payment[1];
        Assert.All(payment, soldier => Assert.True(soldier.HasSummoningSickness));
        game.Script(you).QueueChoice(_ => [.. payment]);

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), target));
        Assert.All(payment, soldier => Assert.True(soldier.IsTapped));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.All(payment.Where(soldier => soldier != target), soldier => Assert.Equal(ZoneType.Battlefield, soldier.Zone));
    }
}
