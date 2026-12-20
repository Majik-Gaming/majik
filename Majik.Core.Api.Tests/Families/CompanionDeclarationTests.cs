using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AllAbleBlockersInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(6262, "row:b35aff9e37c7", "row:f785553afa00")]
public sealed class CompanionDeclarationTests
{
    private const string AttackMarker = CombatDeclarationRules.CantAttackAloneKeyword;
    private const string BlockMarker = CombatDeclarationRules.CantBlockAloneKeyword;
    private const string Combined = "This creature can't attack or block alone.";
    private const string BlockOnly = "This creature can't block alone.";
    private static readonly CombatDeclarationFamily Family = new();

    public static TheoryData<string, bool> PrintedCards() => new()
    {
        { "Bonded Horncrest", true }, { "Craven Hulk", false }, { "Ember Beast", true },
        { "Jackal Familiar", true }, { "Loyal Pegasus", true }, { "Mogg Flunkies", true },
    };

    internal static void CheckRestriction(TestGame game, Permanent card, Player controller, Player foe, bool restrictsAttack)
    {
        var attacker = Put(game, foe, "Grizzly Bears");
        var otherAttacker = Put(game, foe, "Hill Giant");
        var ally = Put(game, controller, "Craw Wurm");
        var blocks = Request(game, controller, attacker, otherAttacker);
        Assert.Contains("can't block alone", blocks.Check(Block(attacker, card)));
        var split = new BlockPlan([new(card, attacker), new(ally, otherAttacker)]);
        Assert.Null(blocks.Check(split));
        Assert.Equal(split.Blockers, blocks.Repair(split).Blockers);
        Assert.Null(blocks.Check(blocks.Default));

        card.ClearSummoningSickness();
        ally.ClearSummoningSickness();
        var attacks = AttackRequestFor(game, controller, card, ally);
        var alone = new CombatPlan([new(card, foe)]);
        if (restrictsAttack) Assert.Contains("can't attack alone", attacks.Check(alone));
        else Assert.Null(attacks.Check(alone));
        var otherDefender = game.Players.FirstOrDefault(p => p != controller && p != foe) ?? foe;
        var together = new CombatPlan([new(card, foe), new(ally, otherDefender)]);
        Assert.Null(attacks.Check(together));
        Assert.Equal(together.Attackers, attacks.Repair(together).Attackers);
    }

    private static AttackRequest AttackRequestFor(TestGame game, Player controller, params Permanent[] eligible) =>
        new(controller, eligible, game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    [Theory]
    [MemberData(nameof(PrintedCards))]
    public void ThePrintedLineRoundTripsAndTheBuiltCardHasOnlyItsOwnMarkers(string name, bool restrictsAttack)
    {
        var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = restrictsAttack ? Combined : BlockOnly;
        var reading = Assert.IsType<LineReading>(Family.Read(entity, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading)));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), entity));
        using var game = new TestGame();
        var creature = Put(game, game.Bob, name);
        if (creature.Definition is null)
            KeywordBinder.Bind(creature, entity, game.Bob, game.Services.Effects);
        Assert.Single(creature.Abilities.OfType<KeywordAbility>(), k => k.Keyword == BlockMarker);
        Assert.Equal(restrictsAttack ? 1 : 0, creature.Abilities.OfType<KeywordAbility>().Count(k => k.Keyword == AttackMarker));
        Assert.False(KeywordNames.TryCanonical(BlockMarker, out _));
        Assert.False(KeywordNames.TryCanonical(AttackMarker, out _));
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared));
        Assert.All(CardRecords.All[name].Lines, line => Assert.True(line.IsProved));
    }

    [Theory]
    [InlineData("This creature can't attack alone.")]
    [InlineData("Target creature can't block alone.")]
    [InlineData("Enchanted creature can't attack or block alone.")]
    [InlineData("This creature can't block alone this turn.")]
    [InlineData("This creature can't block alone unless you control a Goblin.")]
    [InlineData("This creature can't block alone. Draw a card.")]
    [InlineData("Create a token with \"This creature can't attack or block alone.\"")]
    [InlineData("As long as you control a Goblin, this creature can't block alone.")]
    [InlineData("A different creature can't block alone.")]
    public void ReadsNeitherOtherWordingsNorAnEmbeddedSentence(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text }, text));

    [Fact]
    public void ReadsARealShortNameAndKeepsWojekBodyguardRefused()
    {
        const string shortened = "Brutus can't block alone.";
        var named = new CardEntity { Name = "Brutus, the Loud", TypeLine = "Legendary Creature — Ogre", OracleText = shortened };
        Assert.Equal(shortened, Family.TryRender(Family.Read(named, shortened + " (Reminder text.)")!));
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature // Creature", OracleText = BlockOnly }, BlockOnly));
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment", OracleText = Combined }, Combined));
        var wojek = EmbeddedCardRepository.Shared.GetByName("Wojek Bodyguard")!;
        Assert.NotNull(Family.Read(wojek, Combined));
        Assert.NotEmpty(CardPlayability.RefusedIn([wojek.Name], EmbeddedCardRepository.Shared));
    }

    [Fact]
    public async Task ABlockCompanionMustBeDistinctLocalAndFreeToBeRequired()
    {
        using var game = new TestGame(carol: new());
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        var restricted = Put(game, game.Bob, "Craven Hulk");
        var otherSeat = Put(game, game.Carol, "Mogg Flunkies");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.AdditionalBlocksThisTurn(restricted, 1));
        effects.Register(RuleEffects.BlockEachAttackerThisTurn(restricted));

        var local = Request(game, game.Bob, first, second);
        Assert.Equal(0, local.RequirementsToObey);
        Assert.Contains("can't block alone", local.Check(new BlockPlan([new(restricted, first), new(restricted, second)])));
        Assert.NotNull(local.Check(new BlockPlan([new(restricted, first), new(otherSeat, second)])));
        Assert.Empty(local.Repair(Block(first, restricted)).Blockers);
        var bot = new Majik.Bot.BotPlayerAgent(game.Bob,
            new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 6262));
        var chosen = await bot.DeclareBlockersAsync(game.Context(game.Bob).Declaring(local), [first, second], [restricted]);
        Assert.Empty(chosen.Blockers);

        var partner = Put(game, game.Bob, "Mogg Flunkies");
        local = Request(game, game.Bob, first, second);
        Assert.Equal(2, local.RequirementsToObey);
        Assert.Equal(2, local.Default.Blockers.Count(b => b.Blocker == restricted));
        Assert.Equal(local.Default.Blockers, local.Repair(BlockPlan.None).Blockers);
        Assert.Null(local.Check(local.Default));
        effects.Register(AbilityEffects.Grant(first, "Menace"));
        Assert.Contains("except by 2 or more creatures", local.Check(new BlockPlan([new(restricted, first), new(partner, second)])));
        Assert.Null(local.Check(new BlockPlan([new(restricted, first), new(partner, first), new(restricted, second)])));

        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(b => b == partner ? 1 : 0));
        game.AddMana(game.Bob, "{1}");
        Assert.Equal(0, local.RequirementsToObey);
        Assert.Empty(local.Default.Blockers);
        Assert.Null(local.Check(BlockPlan.None));
        Assert.Null(local.Check(new BlockPlan([new(restricted, first), new(partner, first), new(restricted, second)])));
    }

    [Fact]
    public void AnAttackCompanionMayAttackAnotherSeatAndCanNeverBeRequiredToPay()
    {
        using var game = new TestGame(carol: new());
        var restricted = Put(game, game.Alice, "Bonded Horncrest");
        var effects = game.Services.Effects;
        effects.Register(AbilityEffects.Grant(restricted, CombatAbilities.AttacksEachCombat));
        var alone = new CombatPlan([new(restricted, game.Bob)]);
        var request = AttackRequestFor(game, game.Alice, restricted);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Empty(request.Repair(alone).Attackers);

        var partner = Put(game, game.Alice, "Mogg Flunkies");
        var together = new CombatPlan([new(restricted, game.Bob), new(partner, game.Carol)]);
        request = AttackRequestFor(game, game.Alice, restricted, partner);
        Assert.Null(request.Check(together));
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Equal(2, request.Repair(alone).Attackers.Count);
        Assert.NotNull(request.Check(CombatPlan.None));

        game.Services.AttackRestrictions.Register(new CompanionTax(partner));
        game.AddMana(game.Alice, "{1}");
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Empty(request.Repair(alone).Attackers);
        Assert.Null(request.Check(together));
        Assert.Equal(together.Attackers, request.Repair(together).Attackers);
    }


    [Fact]
    public async Task APartnerKilledAfterDeclarationDoesNotUndoEitherBlock()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        var restricted = Put(game, game.Bob, "Craven Hulk");
        var partner = Put(game, game.Bob, "Grizzly Bears");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(restricted, first), new(partner, second)]));
        game.Script(game.Alice).QueueTargets([partner]);
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "{R}");
            return new PriorityAction.CastSpell(bolt, []);
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Graveyard, partner.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Battlefield, restricted.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    private sealed class CompanionTax(Permanent partner) : AttackRestriction
    {
        public override bool Protects(object defender) => true;
        public override int CostToAttack(Permanent attacker, object defender) => ReferenceEquals(attacker, partner) ? 1 : 0;
    }

    [Fact]
    public void LosingAbilitiesInAForkDoesNotChangeTheOriginalDeclaration()
    {
        using var game = new TestGame();
        var restricted = Put(game, game.Bob, "Craven Hulk");
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var original = Request(game, game.Bob, attacker);
        Assert.NotNull(original.Check(Block(attacker, restricted)));

        var fork = GameStateCloner.Clone(game.Players);
        var blockerCopy = Assert.IsAssignableFrom<Permanent>(fork.CardMap[restricted.InstanceId]);
        var attackerCopy = Assert.IsAssignableFrom<Permanent>(fork.CardMap[attacker.InstanceId]);
        var copiedEffects = blockerCopy.ActiveEffects!;
        var copied = new BlockRequest(blockerCopy.Controller!, [attackerCopy], [blockerCopy], copiedEffects);
        Assert.NotNull(copied.Check(Block(attackerCopy, blockerCopy)));
        copiedEffects.Register(AbilityEffects.LoseAll(blockerCopy));
        Assert.Null(copied.Check(Block(attackerCopy, blockerCopy)));
        Assert.NotNull(original.Check(Block(attacker, restricted)));
    }
}
