using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(BlockingRestrictionFamily))]
[PlaysFamily(BlockingRestrictionFamily.FamilyName)]
public sealed class BlockingRestrictionInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => BlockingRestrictionProofTests.Plays(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    internal static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name);

    internal static BlockRequest Request(TestGame game, Player defender, params Permanent[] attackers) =>
        new(defender, attackers, CombatDeclarationRules.EligibleBlockers(defender, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions);

    private static BlockPlan Block(Permanent attacker, params Permanent[] blockers) =>
        new([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]);

    [Theory]
    [InlineData("Grizzly Bears", "Craven Giant", true)]
    [InlineData("Grizzly Bears", "Cloud Elemental", true)]
    [InlineData("Welkin Tern", "Cloud Elemental", false)]
    [InlineData("Slither Blade", "Craven Giant", false)]
    public void LureRequiresOnlyLegalPairs(string attackerName, string blockerName, bool bearsCanBlock)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, attackerName);
        var blocker = Put(game, game.Bob, blockerName);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "MustBeBlockedByAllAble"));
        var expected = Block(attacker, attackerName == "Welkin Tern" ? [blocker] : bearsCanBlock ? [bears] : []);
        var request = Request(game, game.Bob, attacker);
        Assert.Equal(expected.Blockers.Count, request.RequirementsToObey);
        Assert.Equal(expected.Blockers.Count == 0, request.Check(BlockPlan.None) is null);
        Assert.Null(request.Check(expected));
        Assert.Equal(expected.Blockers, request.Repair(BlockPlan.None).Blockers);
        if (attackerName != "Welkin Tern") Assert.NotNull(request.Check(Block(attacker, blocker)));
        if (blockerName == "Craven Giant") Assert.DoesNotContain(blocker, request.Eligible);
    }

    [Fact]
    public void FlyingOnlyAndMenaceBothApply()
    {
        using var game = new TestGame();
        var flyer = Put(game, game.Alice, "Welkin Tern");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var cloud = Put(game, game.Bob, "Cloud Elemental");
        var second = Put(game, game.Bob, "Cloud Elemental");
        var spider = Put(game, game.Bob, "Gloomwidow");
        var request = Request(game, game.Bob, flyer, bears);
        Assert.Null(request.Check(Block(flyer, cloud)));
        Assert.Null(request.Check(Block(flyer, spider)));
        Assert.NotNull(request.Check(Block(bears, cloud)));
        Assert.NotNull(request.Check(Block(bears, spider)));
        game.Services.Effects.Register(AbilityEffects.Grant(flyer, "Menace"));
        Assert.NotNull(request.Check(Block(flyer, cloud)));
        Assert.Null(request.Check(Block(flyer, cloud, second)));
    }

    [Fact]
    public void BothHalvesAndNamedSelfAreEnforced()
    {
        using var game = new TestGame();
        var outcast = Put(game, game.Alice, "Changeling Outcast");
        var etrata = Put(game, game.Alice, "Etrata, the Silencer");
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        var otherOutcast = Put(game, game.Bob, "Changeling Outcast");
        var ozox = Put(game, game.Bob, "Ozox, the Clattering King");
        var request = Request(game, game.Bob, attacker, etrata, outcast);
        Assert.Null(request.Check(Block(attacker, blocker)));
        Assert.NotNull(request.Check(Block(outcast, blocker)));
        Assert.NotNull(request.Check(Block(etrata, blocker)));
        Assert.NotNull(request.Check(Block(attacker, otherOutcast)));
        Assert.NotNull(request.Check(Block(attacker, ozox)));
    }

    [Fact]
    public void DeclarationReadsCurrentAbilitiesThroughLayerSix()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var slither = Put(game, game.Alice, "Slither Blade");
        var giant = Put(game, game.Bob, "Craven Giant");
        var cloud = Put(game, game.Bob, "Cloud Elemental");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;
        Assert.NotNull(Request(game, game.Bob, bears).Check(Block(bears, cloud)));
        var flying = AbilityEffects.Grant(bears, "Flying");
        effects.Register(flying);
        Assert.Null(Request(game, game.Bob, bears).Check(Block(bears, cloud)));
        effects.Unregister(flying);
        Assert.NotNull(Request(game, game.Bob, bears).Check(Block(bears, cloud)));

        foreach (var (source, plan) in new[] { (giant, Block(bears, giant)), (cloud, Block(bears, cloud)),
                     (slither, Block(slither, blocker)) })
        {
            Assert.NotNull(Request(game, game.Bob, bears, slither).Check(plan));
            var loss = AbilityEffects.LoseAll(source);
            effects.Register(loss);
            Assert.Null(Request(game, game.Bob, bears, slither).Check(plan));
            effects.Unregister(loss);
            Assert.NotNull(Request(game, game.Bob, bears, slither).Check(plan));
        }
    }

    [Theory]
    [InlineData("Invisible Stalker")]
    [InlineData("Blighted Agent")]
    [InlineData("Phantom Warrior")]
    public void FactoryEvasionEndsWhenTheAbilityIsRemoved(string name)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, name);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var plan = Block(attacker, bears);
        Assert.NotNull(Request(game, game.Bob, attacker).Check(plan));
        game.Services.Effects.Register(AbilityEffects.LoseAll(attacker));
        Assert.Null(Request(game, game.Bob, attacker).Check(plan));
    }

    [Theory]
    [InlineData("Bloodbraid Marauder")]
    [InlineData("Bloodghast")]
    [InlineData("Bloodsoaked Champion")]
    [InlineData("Carrion Feeder")]
    [InlineData("Gravecrawler")]
    [InlineData("Phoenix Chick")]
    [InlineData("Scrapheap Scrounger")]
    [InlineData("Vampire Interloper")]
    public void FactoryBlockersContainOneIntrinsicRestriction(string name)
    {
        using var game = new TestGame();
        var card = Put(game, game.Bob, name);
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        Assert.Single(card.Abilities.OfType<KeywordAbility>(), a => a.Keyword == CombatAbilities.CantBlock);
        Assert.NotNull(Request(game, game.Bob, attacker).Check(Block(attacker, card)));
        Assert.False(game.Services.Effects.HasRestriction(card, CombatRestriction.CannotBlock));
        game.Services.Effects.Register(AbilityEffects.LoseAll(card));
        Assert.Null(Request(game, game.Bob, attacker).Check(Block(attacker, card)));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("blink")]
    [InlineData("control")]
    public async Task OnlyLeavingCombatChangesAnEstablishedBlock(string move)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var flyer = Table.Of(game).Put("Welkin Tern");
        var ground = Table.Of(game).Put("Grizzly Bears");
        var cloud = Put(game, game.Bob, "Cloud Elemental");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var declared = game.Record<CreatureBlocksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(flyer, game.Bob), new(ground, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(cloud, flyer), new(bears, ground)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var combat = game.Game.Combat!;
            var effects = game.Services.Effects;
            effects.Register(AbilityEffects.LoseAll(flyer));
            effects.Register(AbilityEffects.Grant(ground, CombatAbilities.Unblockable));
            effects.Register(AbilityEffects.Grant(cloud, CombatAbilities.CantBlock));
            Assert.True(combat.IsBlocking(cloud));
            Assert.True(combat.IsBlocking(bears));
            if (move == "blink")
            {
                game.Leave(cloud, ZoneType.Exile);
                game.Services.Zones.MoveCard(cloud, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            }
            if (move == "control") effects.Register(ControlEffects.Gain(cloud, game.Alice));
            Assert.Equal(move == "none", combat.IsBlocking(cloud));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(2, declared.Count);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(move == "none" ? ZoneType.Graveyard : ZoneType.Battlefield, flyer.Zone);
    }

    [Fact]
    public void PrintedRestrictionsSurviveControlChangesCopiesAndARebuild()
    {
        using var game = new TestGame();
        var giant = Put(game, game.Alice, "Craven Giant");
        var original = Put(game, game.Alice, "Cloud Elemental");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var flyer = Put(game, game.Alice, "Welkin Tern");
        var effects = game.Services.Effects;
        var control = ControlEffects.Gain(giant, game.Bob);
        effects.Register(control);
        Assert.Same(game.Bob, giant.Controller);
        Assert.NotNull(Request(game, game.Bob, bears).Check(Block(bears, giant)));

        var cloudCopy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        var bearCopy = Assert.Single(TokenFactory.CreateCopies(bears, game.Bob, 1, game.Services.Zones));
        game.Leave(original, ZoneType.Exile);
        var request = Request(game, game.Bob, bears, flyer);
        Assert.Null(request.Check(Block(flyer, cloudCopy)));
        Assert.NotNull(request.Check(Block(bears, cloudCopy)));
        Assert.Null(request.Check(Block(bears, bearCopy)));
        Assert.NotNull(request.Check(Block(flyer, bearCopy)));

        var old = giant.Ref;
        game.Leave(giant, ZoneType.Exile);
        game.Services.Zones.MoveCard(giant, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(old, giant.Ref);
        Assert.Same(game.Alice, giant.Controller);
        Assert.NotNull(Request(game, game.Alice, bearCopy).Check(Block(bearCopy, giant)));
        Assert.Single(giant.Abilities.OfType<KeywordAbility>(),
            a => a.Keyword == CombatAbilities.CantBlock);
    }

    [Fact]
    public async Task AnEnteringCopyOfSlitherBladeCannotBeBlocked()
    {
        using var game = new TestGame();
        var original = Put(game, game.Alice, "Slither Blade");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Script(game.Bob).QueueFromBattlefield(original);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Phantasmal Image");
        Assert.Equal(original.Name, game.Services.Effects.Compute(copy).Name);
        Assert.NotNull(Request(game, game.Alice, copy).Check(Block(copy, bears)));
        Assert.True(CombatAbilities.CantBeBlocked(copy));
    }

    [Fact]
    public async Task SimultaneousMovesWithAReplacementLeaveNeitherCreatureInTheBlockOffer()
    {
        using var game = new TestGame();
        var giant = Put(game, game.Bob, "Craven Giant");
        var second = Put(game, game.Bob, "Craven Giant");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register<ZoneMoveIntent>(new ExileFirst(giant));
        var ctx = new ResolutionContext(game.Alice, null, game.Context(), []);
        await game.Services.Zones.MoveCardsToAsync([new(giant, ZoneType.Graveyard), new(second, ZoneType.Graveyard)], ctx);
        Assert.Equal(ZoneType.Exile, giant.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Empty(Request(game, game.Bob, bears).Eligible);
        Assert.NotNull(Request(game, game.Bob, bears).Check(Block(bears, giant, second)));
    }

    private sealed class ExileFirst(Permanent card) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => true;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            ReferenceEquals(intent.Card, card) && intent is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard };
        public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent with { ToZone = ZoneType.Exile };
        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) => Preview(intent, history);
    }

    [Fact]
    public void ASeparateSandboxUsesTheSamePrintedAndLayeredRestrictions()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var slither = Put(game, game.Alice, "Slither Blade");
        var cloud = Put(game, game.Carol, "Cloud Elemental");
        var spider = Put(game, game.Carol, "Giant Spider");
        var fork = SandboxGame.From(game.Players, new GameRandom(5992), _ => new ScriptedAgent());
        var copy = (Permanent)fork.State.CardMap[cloud.InstanceId];
        Assert.NotSame(cloud, copy);
        var live = CombatDeclarationRules.LegalBlocks([bears, slither], [cloud, spider], game.Services.Effects);
        using (fork.Game.EnterScope())
        {
            var attackers = new[] { bears, slither }.Select(a => (Permanent)fork.State.CardMap[a.InstanceId]).ToArray();
            var blockers = new[] { copy, (Permanent)fork.State.CardMap[spider.InstanceId] };
            var effects = fork.Game.Services.Effects;
            var before = CombatDeclarationRules.LegalBlocks(attackers, blockers, effects);
            Assert.Equal(live.Keys.Select(b => b.InstanceId), before.Keys.Select(b => b.InstanceId));
            Assert.Equal(bears.InstanceId, Assert.Single(Assert.Single(before).Value).InstanceId);
            effects.Register(AbilityEffects.LoseAll(copy));
            Assert.Same(attackers[0], Assert.Single(CombatDeclarationRules.LegalBlocks(attackers, blockers, effects)[copy]));
        }
        Assert.DoesNotContain(cloud, CombatDeclarationRules.LegalBlocks([bears, slither], [cloud, spider], game.Services.Effects));
    }

    [Theory]
    [InlineData("Grizzly Bears", "Craven Giant", false)]
    [InlineData("Grizzly Bears", "Cloud Elemental", false)]
    [InlineData("Slither Blade", "Grizzly Bears", false)]
    [InlineData("Grizzly Bears", "Grizzly Bears", true)]
    public void CoreBotOffersLegalBlocksBeforeTheDeclarationJudge(string attackerName, string blockerName, bool legal)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 1));
        var attacker = Put(game, game.Alice, attackerName);
        var blocker = Put(game, game.Bob, blockerName);
        var plan = HeuristicBotAgent.ProposeBlocks(game.Context(game.Bob), [attacker], [blocker]);
        Assert.Equal(legal ? Block(attacker, blocker).Blockers : BlockPlan.None.Blockers, plan.Blockers);
    }

    [Fact]
    public async Task CoreBotAttacksThroughAnOtherwiseLosingBlock()
    {
        using var game = new TestGame();
        var slither = Put(game, game.Alice, "Slither Blade");
        slither.ClearSummoningSickness();
        Put(game, game.Bob, "Hill Giant");
        var bot = new HeuristicBotAgent();
        var context = game.Context();
        var attack = await bot.DeclareAttackersAsync(context, [slither]);
        Assert.Same(slither, Assert.Single(attack.Attackers).Attacker);
        game.Services.Effects.Register(AbilityEffects.LoseAll(slither));
        Assert.Empty((await bot.DeclareAttackersAsync(context, [slither])).Attackers);
    }
}
