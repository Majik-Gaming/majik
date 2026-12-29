using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1a–c — "All creatures able to block this creature do so." is one requirement for each creature able to
/// block it, and two independent copies of the line (printed and granted, or two grants) are two requirements
/// each. A creature that can't legally block it, or would have to pay a cost (509.1d), is not required to.
/// </summary>
[Trait("Category", "Guard")]
[CatalogOwner(typeof(CombatDeclarationFamily))]
[PlaysFamily(CombatDeclarationFamily.FamilyName)]
public sealed class AllAbleBlockersInAGameTests
{
    // Every card with a definition that prints the line holds. Nath's Elite, Nessian Boar and Shinen of Life's
    // Roar print it too, have no definition and stay refused for their other lines.
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => new CardLineGame((name, lines) =>
    {
        var game = new AllAbleBlockersInAGameTests();
        foreach (var line in lines)
        {
            switch (line.Parameters)
            {
                case "all-able":
                    game.ThePrintedLineRequiresEveryAbleCreature(name);
                    break;
                case "cant-block-alone":
                    CannotBlockAlone(name);
                    break;
                case "cant-attack-or-block-alone":
                    game.ItNeitherAttacksNorBlocksAlone(name);
                    break;
                default:
                    throw new InvalidOperationException($"No combat declaration proof for {line.Parameters}.");
            }
        }
        return Task.CompletedTask;
    });

    private const string Lure = CombatAbilities.AllAbleBlockers;

    internal static Permanent Put(TestGame game, Player player, string name) =>
        (Permanent)game.Place(player, name);

    internal static BlockRequest Request(TestGame game, Player defender, params Permanent[] attackers) =>
        new(defender, attackers, CombatDeclarationRules.EligibleBlockers(defender, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions);

    internal static BlockPlan Block(Permanent attacker, params Permanent[] blockers) =>
        new([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]);

    private static BlockPlan Pairs(params (Permanent Blocker, Permanent Attacker)[] pairs) =>
        new([.. pairs.Select(p => new BlockerDeclaration(p.Blocker, p.Attacker))]);

    private static void Required(BlockRequest request, BlockPlan expected)
    {
        Assert.Equal(expected.Blockers.Count, request.RequirementsToObey);
        Assert.Null(request.Check(expected));
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.Null(request.Check(request.Default));
        Assert.Equal(expected.Blockers.Count, request.Repair(BlockPlan.None).Blockers.Count);
    }

    [Theory]
    [InlineData("Breaker of Armies")]
    [InlineData("Elvish Bard")]
    [InlineData("Golgari Decoy")]
    [InlineData("Ochran Assassin")]
    [InlineData("Prized Unicorn")]
    [InlineData("Taunting Elf")]
    [InlineData("Treeshaker Chimera")]
    [InlineData("Nath's Elite")]
    public void ThePrintedLineRequiresEveryAbleCreature(string name)
    {
        using var game = new TestGame();
        var card = Put(game, game.Alice, name);
        Assert.Single(card.Abilities.OfType<KeywordAbility>(), a => a.Keyword == Lure);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var spider = Put(game, game.Bob, "Giant Spider");
        var wall = Put(game, game.Bob, "Craven Giant"); // can't block
        var tapped = Put(game, game.Bob, "Grizzly Bears");
        tapped.Tap();
        var request = Request(game, game.Bob, card);
        Required(request, Block(card, bears, spider));
        Assert.DoesNotContain(wall, request.Default.Blockers.Select(d => d.Blocker));
        Assert.DoesNotContain(tapped, request.Eligible);
        Assert.NotNull(request.Check(Block(card, bears)));
    }

    [Fact]
    public void TauntingElfMakesTheBearBlockIt()
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var other = Put(game, game.Alice, "Grizzly Bears");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var request = Request(game, game.Bob, other, elf);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(Block(other, bears)));
        Assert.Null(request.Check(Block(elf, bears)));
        Assert.Equal(Block(elf, bears).Blockers, request.Repair(Block(other, bears)).Blockers);
    }

    [Fact]
    public void TwoCopiesOfTheRequirementOnOneAttackerOutweighOneOnAnother()
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var unicorn = Put(game, game.Alice, "Prized Unicorn");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;

        // One each: either block obeys one requirement (CR 509.1c).
        var request = Request(game, game.Bob, unicorn, elf);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Null(request.Check(Block(elf, bears)));
        Assert.Null(request.Check(Block(unicorn, bears)));

        // Printed on the Elf plus a grant: exactly two.
        var grant = AbilityEffects.Grant(elf, Lure);
        effects.Register(grant);
        Assert.Equal(2, effects.CountKeywordInstances(elf, Lure));
        request = Request(game, game.Bob, unicorn, elf);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Null(request.Check(Block(elf, bears)));
        Assert.NotNull(request.Check(Block(unicorn, bears)));
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.Equal(Block(elf, bears).Blockers, request.Default.Blockers);
        Assert.Equal(Block(elf, bears).Blockers, request.Repair(Block(unicorn, bears)).Blockers);

        // Losing one makes either legal again.
        effects.Unregister(grant);
        request = Request(game, game.Bob, unicorn, elf);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Null(request.Check(Block(unicorn, bears)));
    }

    [Theory]
    [InlineData("Lure")]
    [InlineData("Nemesis Mask")]
    public void AnAttachmentsRequirementAddsToThePrintedOne(string attachment)
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var unicorn = Put(game, game.Alice, "Prized Unicorn");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var plain = Put(game, game.Alice, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, attachment);
        // CR 702.1 — one attachment is one instance, moved from creature to creature.
        aura.AttachTo(plain);
        Assert.Equal(1, game.Services.Effects.CountKeywordInstances(plain, Lure));
        aura.AttachTo(elf);
        Assert.Equal(0, game.Services.Effects.CountKeywordInstances(plain, Lure));
        Assert.Equal(2, game.Services.Effects.CountKeywordInstances(elf, Lure));
        var request = Request(game, game.Bob, unicorn, elf);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(Block(unicorn, bears)));
        Assert.Null(request.Check(Block(elf, bears)));
    }

    [Fact]
    public void TwoAttachedGrantsAreIndependentAndNeitherIsCopied()
    {
        using var game = new TestGame();
        var host = Put(game, game.Alice, "Hill Giant");
        var copy = Put(game, game.Alice, "Grizzly Bears");
        var mask = Put(game, game.Alice, "Nemesis Mask");
        var aura = Put(game, game.Alice, "Lure");
        Put(game, game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;
        mask.AttachTo(host);
        aura.AttachTo(host);
        var request = Request(game, game.Bob, host, copy);
        Assert.Equal(2, request.RequirementsToObey);
        CopyEffects.RegisterCopy(effects, copy, host);
        Assert.Equal(0, effects.CountKeywordInstances(copy, Lure));
        var loss = AbilityEffects.LoseAll(host);
        effects.Register(loss);
        Assert.Equal(0, request.RequirementsToObey);
        effects.Unregister(loss);
        Assert.Equal(2, request.RequirementsToObey);
        mask.AttachTo(copy);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Equal(1, effects.CountKeywordInstances(copy, Lure));
    }

    [Fact]
    public void EveryAbleBlockerIsSharedAmongTheLuresAndASecondCopyDecidesThePreference()
    {
        using var game = new TestGame();
        var first = Put(game, game.Alice, "Taunting Elf");
        var second = Put(game, game.Alice, "Prized Unicorn");
        var plain = Put(game, game.Alice, "Grizzly Bears");
        var blockers = new[] { "Grizzly Bears", "Giant Spider", "Hill Giant" }
            .Select(n => Put(game, game.Bob, n)).ToArray();

        // Capacity one: every able creature blocks one of the lured attackers, however they are shared.
        var request = Request(game, game.Bob, first, second, plain);
        Assert.Equal(3, request.RequirementsToObey);
        Assert.Null(request.Check(Pairs((blockers[0], first), (blockers[1], second), (blockers[2], second))));
        Assert.Null(request.Check(Pairs((blockers[0], first), (blockers[1], first), (blockers[2], first))));
        Assert.NotNull(request.Check(Pairs((blockers[0], first), (blockers[1], second), (blockers[2], plain))));

        // A second copy on the first one: now every creature must block it.
        game.Services.Effects.Register(AbilityEffects.Grant(first, Lure));
        request = Request(game, game.Bob, first, second, plain);
        Assert.Equal(6, request.RequirementsToObey);
        Assert.Null(request.Check(Pairs((blockers[0], first), (blockers[1], first), (blockers[2], first))));
        Assert.NotNull(request.Check(Pairs((blockers[0], first), (blockers[1], first), (blockers[2], second))));

        // Capacity two: each creature that can blocks both.
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(blockers[0], 1));
        request = Request(game, game.Bob, first, second, plain);
        Assert.Equal(7, request.RequirementsToObey);
        Assert.Null(request.Check(Pairs((blockers[0], first), (blockers[0], second),
            (blockers[1], first), (blockers[2], first))));
        Assert.NotNull(request.Check(Pairs((blockers[0], first), (blockers[1], first), (blockers[2], first))));
    }

    [Fact]
    public void AMenaceLureNeedsACompanionAndALoneAbleCreatureIsNotRequired()
    {
        using var game = new TestGame();
        var lured = Put(game, game.Alice, "Taunting Elf");
        game.Services.Effects.Register(AbilityEffects.Grant(lured, "Menace"));
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var request = Request(game, game.Bob, lured);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(BlockPlan.None));
        Assert.NotNull(request.Check(Block(lured, bears)));

        var spider = Put(game, game.Bob, "Giant Spider");
        request = Request(game, game.Bob, lured);
        Assert.Equal(2, request.RequirementsToObey);
        Required(request, Block(lured, bears, spider));
    }

    [Fact]
    public void AFlyingLureRequiresOnlyCreaturesThatCanBlockIt()
    {
        using var game = new TestGame();
        var lured = Put(game, game.Alice, "Taunting Elf");
        game.Services.Effects.Register(AbilityEffects.Grant(lured, "Flying"));
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var spider = Put(game, game.Bob, "Giant Spider");
        var request = Request(game, game.Bob, lured);
        Required(request, Block(lured, spider));
        Assert.NotNull(request.Check(Block(lured, spider, bears)));
    }

    [Fact]
    public void ACreatureThatCantBlockAloneNeedsAnotherAbleCreature() => CannotBlockAlone("Mogg Flunkies");

    private static void CannotBlockAlone(string name)
    {
        using var game = new TestGame();
        var lured = Put(game, game.Alice, "Taunting Elf");
        var flunkies = Put(game, game.Bob, name);
        var request = Request(game, game.Bob, lured);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.NotNull(request.Check(Block(lured, flunkies)));

        var bears = Put(game, game.Bob, "Grizzly Bears");
        request = Request(game, game.Bob, lured);
        Required(request, Block(lured, flunkies, bears));
    }

    [Theory]
    [InlineData("Mogg Flunkies")]
    public void ItNeitherAttacksNorBlocksAlone(string name)
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var alone = Put(game, game.Bob, name);
        Assert.NotNull(Request(game, game.Bob, elf).Check(Block(elf, alone)));

        var attack = new AttackRequest(game.Bob, [alone], [game.Alice], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.NotNull(attack.Check(new CombatPlan([new AttackerDeclaration(alone, game.Alice)])));

        var bears = Put(game, game.Bob, "Grizzly Bears");
        Assert.Null(Request(game, game.Bob, elf).Check(Block(elf, alone, bears)));
    }

    [Fact]
    public void ACostToBlockIsNeverRequired()
    {
        using var game = new TestGame();
        var lured = Put(game, game.Alice, "Taunting Elf");
        game.Services.Effects.Register(AbilityEffects.Grant(lured, Lure));
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var spider = Put(game, game.Bob, "Giant Spider");
        game.Services.AttackRestrictions.Register(new BlockCost((b, _) => ReferenceEquals(b, spider) ? 1 : 0));
        game.AddMana(game.Bob, "{1}");
        var request = Request(game, game.Bob, lured);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Null(request.Check(Block(lured, bears)));
        Assert.Null(request.Check(Block(lured, bears, spider)));
        Assert.Equal(Block(lured, bears).Blockers, request.Repair(BlockPlan.None).Blockers);
    }

    [Fact]
    public void ControlCopiesLostAbilitiesAndAForkKeepEachRequirementOnItsOwnObject()
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(AbilityEffects.Grant(elf, Lure));

        // A copy has the printed requirement only (CR 707.2).
        var copy = Assert.Single(TokenFactory.CreateCopies(elf, game.Bob, 1, game.Services.Zones));
        Assert.Equal(2, effects.CountKeywordInstances(elf, Lure));
        Assert.Equal(1, effects.CountKeywordInstances(copy, Lure));

        // Whoever controls the attacker, the requirement is on the creature (CR 109.5).
        effects.Register(ControlEffects.Gain(elf, game.Bob));
        var aliceBears = Put(game, game.Alice, "Grizzly Bears");
        var request = Request(game, game.Alice, elf, copy);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Null(request.Check(Block(elf, aliceBears)));
        Assert.NotNull(request.Check(Block(copy, aliceBears)));

        var fork = GameStateCloner.Clone(game.Players);
        var forked = Assert.IsAssignableFrom<Permanent>(fork.CardMap[elf.InstanceId]);
        Assert.NotSame(elf, forked);
        Assert.Equal(2, forked.ActiveEffects!.CountKeywordInstances(forked, Lure));
        forked.ActiveEffects!.Register(AbilityEffects.LoseAll(forked));
        Assert.Equal(0, forked.ActiveEffects!.CountKeywordInstances(forked, Lure));
        Assert.Equal(2, effects.CountKeywordInstances(elf, Lure));

        var loss = AbilityEffects.LoseAll(elf);
        effects.Register(loss);
        Assert.False(CombatAbilities.MustBeBlockedByAllAble(elf));
        Assert.Equal(1, Request(game, game.Alice, elf, copy).RequirementsToObey);
        effects.Unregister(loss);
        Assert.Equal(2, effects.CountKeywordInstances(elf, Lure));
    }

    [Fact]
    public void ACreatureThatLeavesAndReturnsHasOneRequirementAgain()
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(elf, Lure));
        var old = elf.Ref;
        game.Leave(elf, ZoneType.Exile);
        game.Services.Zones.MoveCard(elf, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(old, elf.Ref);
        Assert.Equal(1, game.Services.Effects.CountKeywordInstances(elf, Lure));
        Required(Request(game, game.Bob, elf), Block(elf, bears));
    }

    [Fact]
    public void EachDefendingPlayerAtATableOfThreeAnswersForTheirOwnAttackers()
    {
        using var game = new TestGame(carol: new());
        var elf = Put(game, game.Alice, "Taunting Elf");
        var unicorn = Put(game, game.Alice, "Prized Unicorn");
        var bobs = Put(game, game.Bob, "Grizzly Bears");
        var carols = Put(game, game.Carol, "Grizzly Bears");
        var bob = Request(game, game.Bob, elf);
        var carol = Request(game, game.Carol, unicorn);
        Required(bob, Block(elf, bobs));
        Required(carol, Block(unicorn, carols));
        Assert.NotNull(bob.Check(Block(elf, carols)));
        Assert.Empty(Request(game, game.Bob, unicorn).Eligible.Except([bobs]));
    }

    [Fact]
    public async Task TheBotBlocksTheLureItIsRequiredTo()
    {
        using var game = new TestGame();
        var elf = Put(game, game.Alice, "Taunting Elf");
        var unicorn = Put(game, game.Alice, "Prized Unicorn");
        game.Services.Effects.Register(AbilityEffects.Grant(elf, Lure));
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var request = Request(game, game.Bob, unicorn, elf);
        var plan = HeuristicBotAgent.ProposeBlocks(game.Context(game.Bob), [unicorn, elf], [bears]);
        Assert.Null(request.Check(request.Repair(plan)));
        var bot = new Majik.Bot.BotPlayerAgent(game.Bob,
            new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 6261));
        var chosen = await bot.DeclareBlockersAsync(game.Context(game.Bob).Declaring(request), [unicorn, elf], [bears]);
        Assert.Null(request.Check(chosen));
        Assert.Equal(Block(elf, bears).Blockers, chosen.Blockers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault] // declaring no block is refused (CR 509.1c) and the engine's fallback blocks
    public async Task TheRequirementHoldsInARealCombat(bool deathtouch)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), bob: new TestSeat(Deck: ScenarioKit.Library));
        var lured = Put(game, game.Alice, deathtouch ? "Ochran Assassin" : "Prized Unicorn");
        lured.ClearSummoningSickness();
        var first = Put(game, game.Bob, "Hill Giant");
        var second = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(lured, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, lured.Zone);
        // CR 702.2b — deathtouch: any damage from the Assassin is lethal.
        if (deathtouch) Assert.True(first.Zone == ZoneType.Graveyard || second.Zone == ZoneType.Graveyard);
    }
}
