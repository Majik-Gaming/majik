using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticDeclarationInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SentryCanMeetItsOwnPowerConditionAndKeepsAttackingAfterShrinking(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var factory = new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects);
        var card = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName("Bristlepack Sentry")!).Card;
        var sentry = game.Place(game.Alice, (Permanent)(card is null
            ? factory.Create("Bristlepack Sentry", game.Alice)
            : DefinitionBuild.Build(card.Definition, game.Alice)));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var effects = game.Services.Effects;
        var attack = new CombatPlan([new(sentry, game.Bob)]);

        AttackRequest Offer() => new(game.Alice, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, effects),
            game.Players, effects, game.Services.AttackRestrictions);

        Assert.DoesNotContain(sentry, Offer().Eligible);
        var pump = PtEffects.PumpUntilEndOfTurn(sentry, 1, 0);
        effects.Register(pump);
        Assert.Contains(sentry, Offer().Eligible);
        Assert.Null(Offer().Check(attack));

        game.Script(game.Alice).QueueAttackers(attack);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            effects.Unregister(pump);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(17, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FallingUnderMoatCancelsTheRequirementButDoesNotCancelADeclaredAttack(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var ground = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var airborne = (Permanent)game.Place(game.Alice, "Serra Angel");
        var aura = Put(game, game.Bob, "Furor of the Bitten");
        aura.AttachTo(ground);
        var moat = Put(game, game.Bob, "Moat");
        game.Place(game.Alice, "Forest", ZoneType.Library);

        var request = Offer(game, game.Alice);
        Assert.DoesNotContain(ground, request.Eligible);
        Assert.Contains(airborne, request.Eligible);
        Assert.DoesNotContain(ground, request.MustAttack);
        Assert.Null(request.Check(CombatPlan.None));

        game.Leave(moat, ZoneType.Hand);
        request = Offer(game, game.Alice);
        Assert.Contains(ground, request.MustAttack);
        Assert.NotNull(request.Check(CombatPlan.None));
        var plan = new CombatPlan([new(ground, game.Bob)]);
        Assert.Null(request.Check(plan));
        game.Script(game.Alice).QueueAttackers(plan);
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.MoveOntoBattlefield(game.Bob, moat);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Same(ground, Assert.Single(attacks).Attacker);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ComparingCreatureCountsChangesTheOfferedDestinationsAndBlocksPerSeat()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var goon = Put(game, game.Alice, "Goblin Goon");
        var companion = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobBear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carolBear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Carol, "Hill Giant");
        var fourth = game.Players[3];
        game.Place(fourth, "Grizzly Bears");
        game.Place(fourth, "Grizzly Bears");
        game.Place(fourth, "Grizzly Bears");
        var walker = game.Place(game.Bob, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var battle = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");

        var request = Offer(game, game.Alice);
        Assert.Equal(new object[] { game.Bob, walker, battle }, request.DefendersFor(goon));
        Assert.NotNull(request.Check(new CombatPlan([new(goon, game.Carol)])));
        Assert.Null(request.Check(new CombatPlan([new(goon, battle)])));
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, goon, bobBear));
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, goon, carolBear));

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        companion.Tap();
        bobBear.Tap();
        game.Bob.LoseLife(19);
        request = Offer(game, game.Alice);
        var context = game.Context().Declaring(request);
        foreach (var bot in new IPlayerAgent[] { new HeuristicBotAgent(), new BotPlayerAgent(game.Alice,
            new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1)) })
        {
            var plan = await bot.DeclareAttackersAsync(context, request.Eligible);
            Assert.Null(request.Check(plan));
            Assert.Equal(new AttackerDeclaration(goon, game.Bob), Assert.Single(plan.Attackers));
        }
    }

    [Fact]
    public async Task TheArtifactOfOneDefenderDoesNotCloseAnotherDefendersBlock()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spy = Put(game, game.Alice, "Neurok Spy");
        var anotherSpy = Put(game, game.Alice, "Neurok Spy");
        var artifact = (Permanent)game.Place(game.Bob, "Mind Stone");
        var bobBear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carolBear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Library);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(spy, game.Bob), new(anotherSpy, game.Carol)]));
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(carolBear, anotherSpy)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, carolBear, anotherSpy));
            Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, bobBear, spy));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            artifact.ChangeController(game.Carol);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, anotherSpy.Zone);
        Assert.Equal(ZoneType.Graveyard, carolBear.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCastsEnableOnlyTheConditionsForTheirOwnSpellKinds(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var runner = Put(game, game.Alice, "Relic Runner");
        var cohort = Put(game, game.Alice, "Goblin Cohort");
        var snapper = Put(game, game.Alice, "Silburlind Snapper");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, runner));
        Assert.DoesNotContain(cohort, Offer(game, game.Alice).Eligible);
        Assert.DoesNotContain(snapper, Offer(game, game.Alice).Eligible);

        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));
        await game.ResolveAsync();
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, runner));
        Assert.DoesNotContain(cohort, Offer(game, game.Alice).Eligible);
        Assert.Contains(snapper, Offer(game, game.Alice).Eligible);

        var thopter = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, thopter));
        await game.ResolveAsync();
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, runner));
        Assert.Contains(cohort, Offer(game, game.Alice).Eligible);
        Assert.Contains(snapper, Offer(game, game.Alice).Eligible);

        game.Place(game.Bob, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, runner));
        Assert.DoesNotContain(cohort, Offer(game, game.Alice).Eligible);
        Assert.DoesNotContain(snapper, Offer(game, game.Alice).Eligible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SteelsTwoColorsApplyIndependentlyAndDisappearWithTheAura(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Steel of the Godhead", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWW");
        Assert.True(await game.CastAsync(game.Alice, source, bearer));
        await game.ResolveAsync();
        Assert.Same(bearer, source.AttachedTo);

        Assert.Equal((2, 2), StaticBonusProof.Stats(bearer));
        var whiteBlue = ColorEffects.BecomesColors(bearer, [ManaColor.White, ManaColor.Blue]);
        game.Services.Effects.Register(whiteBlue);
        Assert.Equal((4, 4), StaticBonusProof.Stats(bearer));
        Assert.True(bearer.HasEffectiveKeyword("Lifelink"));
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, bearer));

        game.Services.Effects.Register(ColorEffects.BecomesColors(bearer, [ManaColor.White]));
        Assert.Equal((3, 3), StaticBonusProof.Stats(bearer));
        Assert.True(bearer.HasEffectiveKeyword("Lifelink"));
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, bearer));

        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal((2, 2), StaticBonusProof.Stats(bearer));
        Assert.False(bearer.HasEffectiveKeyword("Lifelink"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloakTransfersShroudAndEvasionTogetherWhenEquippedAgain(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var cloak = (Permanent)game.Place(game.Alice, "Whispersilk Cloak", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWWWWWW");
        Assert.True(await game.CastAsync(game.Alice, cloak));
        await game.ResolveAsync();
        var equip = Assert.Single(cloak.Abilities.OfType<EquipActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, equip, first));
        await game.ResolveAsync();
        Assert.Same(first, cloak.AttachedTo);
        Assert.True(first.HasEffectiveKeyword("Shroud"));
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, first));

        Assert.True(await game.ActivateAsync(game.Alice, equip, second));
        await game.ResolveAsync();
        Assert.Same(second, cloak.AttachedTo);
        Assert.False(first.HasEffectiveKeyword("Shroud"));
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, first));
        Assert.True(second.HasEffectiveKeyword("Shroud"));
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanBlock(game, blocker, second));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreatureCountsFollowTheFaceBeingReadWithoutChangingTheLiveAttackOffer(bool readLiveFirst)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var goon = (Permanent)game.Place(game.Alice, "Goblin Goon");
        goon.ClearSummoningSickness();
        var opposingCreature = game.Place(game.Bob, new Creature("Other creature", "{2}", 2, 2));
        var proposedFace = SpellFace.Spell("Other face", ManaCost.Parse("{2}"), CardType.Artifact)
            with { Selection = FaceSelection.Back };
        var generation = game.Services.Effects.Generation;

        if (readLiveFirst) CheckOffer(projected: false);
        using (opposingCreature.ReadAsFace(proposedFace))
        {
            Assert.False(opposingCreature.IsEffectivelyCreature());
            CheckOffer(projected: true);
        }
        Assert.True(opposingCreature.IsEffectivelyCreature());
        CheckOffer(projected: false);

        void CheckOffer(bool projected)
        {
            Assert.Equal(generation, game.Services.Effects.Generation);
            var offer = Offer(game, game.Alice);
            Assert.Equal(projected, offer.Eligible.Contains(goon) && offer.DefendersFor(goon).Contains(game.Bob));
        }
    }

    [Fact]
    public async Task PackedTanglewalkerChecksTheDefendingPlayersArtifactLand()
    {
        const string text = "Each creature you control can't be blocked as long as defending player controls an artifact land.";
        var packed = Assert.Single(GeneratedCardInventory.Entries, row => row.Name == "Tanglewalker");
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(packed.Declaration, game.Alice));
        await StaticDeclarationGame.Verify(game, source, text, omitLine: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotMovesTheEquipmentOnlyWhenItsCombatBenefitImproves(bool desktop)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, desktop
            ? BotSeat.Create(game.Alice, "Default", seed: 37, strategy: "heuristic")
            : new HeuristicBotAgent());
        var current = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var candidate = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        var tools = Put(game, game.Alice, "Thieves' Tools");
        tools.AttachTo(current);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4");

        Assert.Equal(0, AttachmentWorth.Move(game.Alice, tools, candidate));
        await game.ResolveAsync();
        Assert.Same(current, tools.AttachedTo);

        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(current, 2, 0));
        Assert.True(AttachmentWorth.Move(game.Alice, tools, candidate) > 0);
        await game.ResolveAsync();
        Assert.Same(candidate, tools.AttachedTo);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var definition = NamedCardFactory.DeclaredDefinitionOf(name)
            ?? DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!).Card?.Definition;
        Assert.NotNull(definition);
        return game.Place(player, (Permanent)DefinitionBuild.Build(definition, player));
    }

    private static AttackRequest Offer(TestGame game, Player player)
    {
        var effects = game.Services.Effects;
        return new(player, CombatDeclarationRules.EligibleAttackers(player, game.Players, effects),
            game.Players, effects, game.Services.AttackRestrictions);
    }
}
