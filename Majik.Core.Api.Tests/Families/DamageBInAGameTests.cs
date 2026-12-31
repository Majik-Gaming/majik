using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Both bots choose an Aura bearer with several opposing creatures and the Aura’s other printed abilities present.")]
public sealed class DamageBInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Guard Gomazoa", 2, 3, 1)]
    [InlineData("Guard Gomazoa", 4, 3, 1)]
    [InlineData("Fog Bank", 2, 4, 0)]
    [InlineData("Fog Bank", 4, 4, 0)]
    public async Task StandingPreventionDoesNotChangeTrampleAssignment(string name, int seats, int excess, int outgoing)
    {
        using var game = WithDefinitions(seats, name);
        var defender = game.Alice;
        var raider = game.Players[^1];
        var blocker = (Permanent)await game.EnterAsync(defender, name);
        if (outgoing == 0) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(blocker, 2, 0));
        var attacker = (Permanent)game.Place(raider, "Colossal Dreadmaw");
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(raider).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, attacker)]));

        await game.RunTurnAsync(raider);

        Assert.Equal(20 - excess, defender.LifeTotal);
        Assert.True(blocker.IsPresentOnBattlefield);
        Assert.DoesNotContain(hits, hit => hit.TargetCard == blocker);
        Assert.Equal(outgoing, hits.Where(hit => hit.SourceCard == blocker).Sum(hit => hit.Amount));
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    [Fact]
    public async Task TheShieldFollowsItsAttachedCreatureAndStopsWhenItPhasesOut()
    {
        using var game = WithDefinitions(4, "Gaseous Form");
        using var scope = game.Game.EnterScope();
        var first = (Permanent)game.Place(game.Carol, "Hill Giant");
        var second = (Permanent)game.Place(game.Players[3], "Hill Giant");
        var dealer = (Permanent)game.Place(game.Bob, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, "Gaseous Form", "2U", first);
        await game.ResolveAsync();
        var aura = Assert.Single(first.Attachments);
        var hits = game.Record<DamageDealtEvent>();

        Assert.Equal(0, DamageFunnel.Deal(first, 1, dealer, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(dealer, 1, first, combat: true));
        Assert.Empty(hits);
        aura.AttachTo(second);
        Assert.Equal(1, DamageFunnel.Deal(first, 1, dealer, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(second, 1, dealer, combat: true));
        PhaseGroups.Apply([aura], []);
        Assert.Equal(1, DamageFunnel.Deal(second, 1, dealer, combat: true));
        PhaseGroups.Apply([], [aura]);
        Assert.Equal(0, DamageFunnel.Deal(second, 1, dealer, combat: true));
    }

    [Fact]
    public async Task AShieldFollowsThePermanentAndCanBeLostAndRegained()
    {
        using var game = WithDefinitions(4, "Tajic, Legion's Edge");
        using var scope = game.Game.EnterScope();
        var shield = (Permanent)game.Place(game.Alice, "Tajic, Legion's Edge");
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        var other = (Permanent)game.Place(game.Carol, "Hill Giant");
        var dealer = (Permanent)game.Place(game.Bob, "Hill Giant");
        Assert.Equal(0, DamageFunnel.Deal(ally, 1, dealer));
        shield.ChangeController(game.Carol);
        Assert.Equal(1, DamageFunnel.Deal(ally, 1, dealer));
        Assert.Equal(0, DamageFunnel.Deal(other, 1, dealer));
        shield.MarkFaceDown();
        Assert.Equal(1, DamageFunnel.Deal(other, 1, dealer));
        shield.TurnFaceUp();
        Assert.Equal(0, DamageFunnel.Deal(other, 1, dealer));
        await ScenarioKit.Cast(game, game.Bob, "Dress Down", "1U");
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(other, 1, dealer));
        game.Leave(game.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == "Dress Down"), ZoneType.Graveyard);
        Assert.Equal(0, DamageFunnel.Deal(other, 1, dealer));
        game.Leave(shield, ZoneType.Exile);
        Assert.Equal(1, DamageFunnel.Deal(ally, 1, dealer));
        game.Services.Zones.MoveCard(shield, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.Equal(0, DamageFunnel.Deal(ally, 1, dealer));
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        Assert.Equal(3, DamageFunnel.Deal(ally, 3, dealer));
    }

    [Fact]
    public async Task PreventedDamageDoesNotCountForLifelinkOrDeathtouch()
    {
        using var game = WithDefinitions(4, "Fog Bank");
        var blocker = (Permanent)game.Place(game.Alice, "Fog Bank");
        var attacker = (Permanent)game.Place(game.Bob, "Vampire Nighthawk");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Bob.LoseLife(2);

        await game.RunTurnAsync(game.Bob);

        Assert.True(blocker.IsPresentOnBattlefield);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData("Prevent all damage that would be dealt to this creature this turn.")]
    [InlineData("Prevent all damage that would be dealt to this creature by creatures if they didn't attack.")]
    [InlineData("As long as you control another creature, prevent all damage that would be dealt to this creature and draw a card.")]
    [InlineData("If a source would deal damage to you, prevent all but 1 of that damage and gain 1 life.")]
    public void AStandingLineRefusesAnUnrecognizedRider(string text)
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Guard Gomazoa");
        Assert.Null(new StaticDamagePreventionFamily().Read(card, text));
    }

    [Fact]
    public async Task TheAmountIsPreventedForEachSourceInTheSameCombatDamageStep()
    {
        using var game = WithDefinitions(4, "Sphere of Law");
        var attacker = game.Players[3];
        game.Place(game.Alice, "Sphere of Law");
        var redA = (Permanent)game.Place(attacker, "Hill Giant");
        var redB = (Permanent)game.Place(attacker, "Hill Giant");
        var blue = (Permanent)game.Place(attacker, "Phantom Warrior");
        game.Script(attacker).QueueAttackers(new CombatPlan([new(redA, game.Alice), new(redB, game.Alice), new(blue, game.Alice)]));
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(attacker);

        Assert.Equal(16, game.Alice.LifeTotal);
        Assert.Equal([1, 1, 2], hits.Select(hit => hit.Amount).Order());
    }

    [Fact]
    public void TheFiveColorConditionReadsTheBoardOnceUntilItChanges()
    {
        using var game = WithDefinitions(4, "Spirit of Resistance");
        using var scope = game.Game.EnterScope();
        foreach (var name in new[] { "Spirit of Resistance", "Phantom Warrior", "Vampire Nighthawk", "Hill Giant" })
            game.Place(game.Alice, name);
        var green = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var source = game.Place(game.Bob, "Rumbling Baloth");
        var reads = game.Services.Effects.PlayerGuardEvaluations;

        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 2, source));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 2, source));
        Assert.Equal(reads + 1, game.Services.Effects.PlayerGuardEvaluations);

        PhaseGroups.Apply([green], []);
        Assert.Equal(2, DamageFunnel.Deal(game.Alice, 2, source));
        PhaseGroups.Apply([], [green]);
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 2, source));
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AShieldThatDiesInTheSameDamageStepStillCoversTheOtherCreature()
    {
        using var game = WithDefinitions(4, "Temple Altisaur");
        var attacker = game.Players[3];
        var temple = (Permanent)game.Place(game.Alice, "Temple Altisaur");
        var dinosaur = (Permanent)game.Place(game.Alice, "Rampaging Ferocidon");
        var large = (Permanent)game.Place(attacker, "Colossal Dreadmaw");
        var giant = (Permanent)game.Place(attacker, "Hill Giant");
        game.Script(attacker).QueueAttackers(new CombatPlan([new(large, game.Alice), new(giant, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(temple, large), new(dinosaur, giant)]));
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(attacker);

        Assert.Equal(ZoneType.Graveyard, temple.Zone);
        Assert.True(dinosaur.IsPresentOnBattlefield);
        Assert.Equal(1, Assert.Single(hits, hit => hit.TargetCard == dinosaur).Amount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAvoidTheBlockThatDealsDamageWithoutTakingAny(bool shipped)
    {
        using var game = WithDefinitions(4, "Guard Gomazoa");
        using var scope = game.Game.EnterScope();
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var shield = (Permanent)game.Place(game.Bob, "Guard Gomazoa");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(shield, 2, -1));
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        IPlayerAgent bot = shipped ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent();

        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [attacker]);

        Assert.DoesNotContain(plan.Attackers, attack => ReferenceEquals(attack.DefendingPlayerOrPlaneswalker, game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsChooseACreatureTheirSpellCanHurt(bool shipped)
    {
        using var game = WithDefinitions(4, "Cho-Manno, Revolutionary");
        var protectedCreature = game.Place(game.Bob, "Cho-Manno, Revolutionary");
        var bear = game.Place(game.Carol, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        IPlayerAgent bot = shipped ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.DoesNotContain(hits, hit => hit.TargetCard == protectedCreature);
        Assert.Contains(hits, hit => hit.SourceCard == spell && hit.TargetCard == bear);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TheRecipientChoosesTheOrderOfTwoStandingShields(int order)
    {
        using var game = WithDefinitions(4, "Temple Altisaur", "Shield of the Realm");
        game.Place(game.Alice, "Temple Altisaur");
        var dinosaur = (Permanent)game.Place(game.Alice, "Rampaging Ferocidon");
        ((Permanent)game.Place(game.Alice, "Shield of the Realm")).AttachTo(dinosaur);
        game.Script(game.Alice).QueueReplacementOrder(order);
        var hits = game.Record<DamageDealtEvent>();

        await ScenarioKit.Cast(game, game.Players[3], "Lightning Bolt", "R", dinosaur);
        await game.ResolveAsync();

        var choices = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
        Assert.Equal(2, choices.Count);
        Assert.Equal(order, hits.Where(hit => hit.TargetCard == dinosaur).Sum(hit => hit.Amount));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task TheShieldReadsFirstStrikeAsTheDamageSourceLastHadIt(bool firstStrike, int expected)
    {
        using var game = WithDefinitions(4, "Tresserhorn Skyknight");
        var shield = (Permanent)game.Place(game.Alice, "Tresserhorn Skyknight");
        var pinger = (Permanent)game.Place(game.Bob, "Prodigal Pyromancer");
        pinger.ClearSummoningSickness();
        if (firstStrike) game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(pinger, "First strike"));
        var hit = Assert.Single(pinger.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>());

        Assert.True(await game.ActivateAsync(game.Bob, hit, shield));
        game.Leave(pinger, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(expected, shield.MarkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsBlockWithTheCreatureThatCanSurviveTheHit(bool shipped)
    {
        using var game = WithDefinitions(4, "Guard Gomazoa");
        var defender = game.Alice;
        var raider = game.Players[^1];
        var shield = (Permanent)game.Place(defender, "Guard Gomazoa");
        var bear = game.Place(defender, "Grizzly Bears");
        var attacker = (Permanent)game.Place(raider, "Rumbling Baloth");
        game.Script(raider).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        game.SetAgent(defender, shipped ? new BotPlayerAgent(defender, new BotConfig("Default", RandomSeed: 31))
            : new HeuristicBotAgent());
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(raider);

        Assert.Equal(20, defender.LifeTotal);
        Assert.True(bear.IsPresentOnBattlefield);
        Assert.DoesNotContain(hits, hit => hit.TargetCard == shield);
        Assert.Contains(hits, hit => hit.SourceCard == shield && hit.TargetCard == attacker);
    }

    [Fact]
    public async Task TheCopyKeepsItsOwnShieldWhenTheOriginalLeaves()
    {
        using var game = WithDefinitions(4, "Temple Altisaur");
        var original = game.Place(game.Alice, "Temple Altisaur");
        game.SetTurn(game.Bob);
        game.Script(game.Bob).OtherDeclarativeYesNoAnswer = static _ => true;
        game.Script(game.Bob).QueueFromPile(original);
        var copy = await ScenarioKit.Cast(game, game.Bob, "Clone", "3U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, copy.Zone);
        var aliceDinosaur = game.Place(game.Alice, "Rampaging Ferocidon");
        var bobDinosaur = game.Place(game.Bob, "Rampaging Ferocidon");
        var dealer = game.Place(game.Players[3], "Hill Giant");

        using var scope = game.Game.EnterScope();
        game.Leave(original, ZoneType.Graveyard);

        Assert.Equal(3, DamageFunnel.Deal(aliceDinosaur, 3, dealer));
        Assert.Equal(1, DamageFunnel.Deal(bobDinosaur, 3, dealer));
    }

    [Theory]
    [Trait("Category", "Measurement")]
    [InlineData(0, 3)]
    [InlineData(1, 1)]
    [InlineData(100, 0)]
    public void StandingShieldCountReportsAllocationPerHit(int shields, int expected)
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var game = WithDefinitions(4, "Sphere of Law");
        using var scope = game.Game.EnterScope();
        for (var i = 0; i < shields; i++) game.Place(game.Alice, "Sphere of Law");
        var red = new DamageIntent(game.Place(game.Bob, "Hill Giant"), 3, TargetPlayer: game.Alice);
        var blue = new DamageIntent(game.Place(game.Bob, "Phantom Warrior"), 3, TargetPlayer: game.Alice);
        var bus = game.Services.Replacements;
        bus.OrderChooser = static (_, _) =>
            throw new InvalidOperationException("Identical standing shields have no order choice.");
        Assert.Equal(expected, bus.Apply(red)?.Amount ?? 0);
        Assert.Same(blue, bus.Apply(blue));

        const int passes = 200;
        long Measure(DamageIntent hit) => AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < passes; i++) _ = bus.Apply(hit);
        }).ObservedBytes / passes;

        output.WriteLine($"{shields} shields, red hit {expected}, {Measure(red)} bytes per red hit, {Measure(blue)} per blue hit.");
    }

    [Fact]
    public void AStandingShieldUsesTheHistoricQualitiesOfTheNamedSource()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var frame = new StaticDamagePreventionDef(new DamageMatch(
            new(DamageEndpointKind.Filtered, ObjectFilter.Historic), new(DamageEndpointKind.You)));
        game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Enchantment("Historic damage witness", "{0}").WithAbility(frame).Build(), game.Alice));
        var source = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, source));

        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, source));
        var oldObject = source.Ref;
        game.Leave(source, ZoneType.Graveyard);
        game.Place(game.Bob, source, ZoneType.Battlefield);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, source));

        var departed = Assert.IsType<DamageSourceInfo>(DamageSourceInfo.Of(source, oldObject));
        var oldHit = DamageFunnel.IntentFor(game.Alice, 1, source, combat: false, info: departed)!;
        Assert.Null(game.Services.Replacements.Apply(oldHit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsFogAfterArmorLeavesALethalAttack(bool shipped)
    {
        using var game = WithDefinitions(2, "Urza's Armor");
        game.Alice.LifeTotal = 19;
        game.Place(game.Alice, "Urza's Armor");
        game.Place(game.Alice, "Forest");
        var fog = game.Place(game.Alice, "Fog", ZoneType.Hand);
        var attacks = Enumerable.Range(0, 5).Select(_ =>
            new AttackerDeclaration((Permanent)game.Place(game.Bob, "Charging Monstrosaur"), game.Alice)).ToArray();
        game.Script(game.Bob).QueueAttackers(new CombatPlan(attacks));
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, fog.Zone);
    }

    [Theory]
    [InlineData(false, false, 4)]
    [InlineData(true, false, 4)]
    [InlineData(false, true, 6)]
    [InlineData(true, true, 6)]
    public async Task BothBotsDistinguishArmoredAndUnpreventableAttacks(bool shipped, bool unpreventable, int damage)
    {
        using var game = WithDefinitions(2, "Urza's Armor");
        using var scope = game.Game.EnterScope();
        game.Place(game.Bob, "Urza's Armor");
        var scout = (Permanent)game.Place(game.Alice, "Raging Goblin");
        var threat = (Permanent)game.Place(game.Alice, "Charging Monstrosaur");
        if (unpreventable) game.Services.Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        var hits = game.Record<CombatDamageDealtEvent>();

        Assert.Equal(unpreventable, AttackRewardPolicy.CanDealCombatDamage(scout, game.Bob));
        Assert.True(AttackRewardPolicy.CanDealCombatDamage(threat, game.Bob));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(damage, hits.Where(hit => hit.TargetPlayer == game.Bob).Sum(hit => hit.Amount));
        Assert.Equal(unpreventable, hits.Any(hit => hit.SourceCard == scout && hit.TargetPlayer == game.Bob));
    }

    [Theory]
    [InlineData("Gaseous Form", 2, false)]
    [InlineData("Gaseous Form", 2, true)]
    [InlineData("Gaseous Form", 4, false)]
    [InlineData("Gaseous Form", 4, true)]
    [InlineData("Sandskin", 2, false)]
    [InlineData("Sandskin", 2, true)]
    [InlineData("Sandskin", 4, false)]
    [InlineData("Sandskin", 4, true)]
    [InlineData("Ghostly Possession", 2, false)]
    [InlineData("Ghostly Possession", 2, true)]
    [InlineData("Ghostly Possession", 4, false)]
    [InlineData("Ghostly Possession", 4, true)]
    public async Task BothBotsUseAurasThatStopCombatDamageAgainstTheOpposingThreat(string name, int seats, bool shipped)
    {
        using var game = WithDefinitions(seats, name);
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var ours = game.Place(game.Alice, "Ancient Brontodon");
        var threat = game.Place(game.Bob, "Charging Monstrosaur");
        game.Place(game.Bob, "Raging Goblin");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Forest");

        await game.RunTurnAsync(game.Alice);

        Assert.True(ours.IsPresentOnBattlefield);
        Assert.Same(threat, aura.AttachedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepTheirSpellAndAbilityTargetsWithAnUninvolvedFogBank(bool shipped)
    {
        foreach (var extraShield in new[] { false, true })
        {
            using (var game = ThreateningTable(extraShield))
            {
                game.SetAgent(game.Alice, Bot(game.Alice, shipped));
                var spike = game.Place(game.Alice, "Lava Spike", ZoneType.Hand);
                game.Place(game.Alice, "Mountain");
                var hits = game.Record<DamageDealtEvent>();

                await game.RunTurnAsync(game.Alice);

                Assert.Same(game.Bob, Assert.Single(hits, hit => hit.SourceCard == spike).TargetPlayer);
            }

            using (var game = ThreateningTable(extraShield))
            {
                game.SetTurn(game.Alice);
                var bot = Bot(game.Alice, shipped);
                game.SetAgent(game.Alice, bot);
                var pinger = (Permanent)game.Place(game.Alice, "Prodigal Pyromancer");
                var raptor = game.Place(game.Alice, "Ripjaw Raptor");
                pinger.ClearSummoningSickness();
                var hits = game.Record<DamageDealtEvent>();

                var action = Assert.IsType<PriorityAction.ActivateAbility>(
                    await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
                Assert.True(await game.ActAsync(game.Alice, action));
                game.SetAgent(game.Alice, game.Script(game.Alice));
                await game.ResolveAsync();

                Assert.Same(raptor, Assert.Single(hits, hit => hit.SourceCard == pinger).TargetCard);
            }
        }

        static TestGame ThreateningTable(bool extraShield)
        {
            var game = WithDefinitions(4, "Fog Bank");
            game.Place(game.Bob, "Ancient Brontodon");
            game.Place(game.Bob, "Colossal Dreadmaw");
            game.Carol.LifeTotal = 8;
            if (extraShield) game.Place(game.Players[3], "Fog Bank");
            return game;
        }
    }

    [Theory]
    [Trait("Category", "Measurement")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourBotSeatsReportAllocationAndDamagePreviewSearches(bool shipped)
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        string[] shields = ["Urza's Armor", "Bubble Matrix", "Orbs of Warding"];
        foreach (var withShields in new[] { false, true })
        {
            using var game = WithDefinitions(4, shields);
            foreach (var seat in game.Players)
            {
                game.SetAgent(seat, Bot(seat, shipped));
                for (var i = 0; i < 10; i++)
                {
                    var creature = (Permanent)game.Place(seat, i < 4 ? "Charging Monstrosaur" : "Hill Giant");
                    creature.ClearSummoningSickness();
                    if (i < 3 && seat != game.Alice) creature.Tap();
                }
                foreach (var shield in shields)
                    if (withShields) game.Place(seat, shield);
                    else game.Place(seat, DefinitionBuild.Build(CardDefinition.Artifact(shield + " fixture", "{5}").Build(), seat));
            }
            var previews = 0;
            game.Services.Replacements.MeasureDamagePreview = () => previews++;
            var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(
                () => game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 5));
            Assert.Equal(withShields, previews > 0);
            output.WriteLine($"Combat forecasts: shipped={shipped}, shields={withShields}, {bytes:N0} bytes, {previews:N0} searches.");
        }
    }

    private static IPlayerAgent Bot(Majik.Core.Players.Player player, bool shipped) =>
        shipped ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 31)) : new HeuristicBotAgent();

    private static TestGame WithDefinitions(int seats, params string[] names)
    {
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var name in names)
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            var generated = DefinitionGenerator.GenerateReplacing(card);
            Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
            definitions.Add(name, generated.Card!.Definition);
        }
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, definitions: definitions);
    }
}
