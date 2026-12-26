using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1b, performance bound of the pair rule (Majik-Gaming/majik#6138, section 6): the block legality check is asked for each
/// blocker and attacker of every offer, so a pair rule may not allocate for each pair it reads. A warm check of a pair costs the
/// same bytes with a rule on the attacker, with a rule on another creature, and with no rule at all; the rule's own query
/// allocates nothing, for the filters the pool prints (power, color, keyword, type, subtype, supertype, token, "greater
/// power") and for a matching and a near-miss blocker, because a filter reads the layer result the game already has for the
/// blocker as it is when blockers are declared (CR 613.4) and does not rebuild it.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingPairAllocationTests(ITestOutputHelper output)
{
    private const int Checks = 2048;

    [Theory]
    [InlineData("Invisibility", "Wall of Omens", false)]
    [InlineData("Seeker", "Memnite", false)]
    [InlineData("Seeker", "Savannah Lions", true)]
    public void APrintedAttachedExceptionAddsNoBytesToAWarmPair(string name, string legalBlocker, bool activeCopy)
    {
        using var game = new TestGame();
        var fx = game.Services.Effects;
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var otherAttacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var allowed = (Permanent)game.Place(game.Bob, legalBlocker);
        var refused = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Bob, name);
        var lockdown = (Permanent)game.Place(game.Alice, "Luminous Bonds");
        if (activeCopy) CopyEffects.RegisterCopy(fx, otherAttacker, attacker);
        var controlAllowed = WarmTotal(() => BlockLegality.CanBlock(allowed, attacker, fx));
        var controlRefused = WarmTotal(() => BlockLegality.CanBlock(refused, attacker, fx));
        aura.AttachTo(attacker);
        lockdown.AttachTo(allowed);
        Assert.True(fx.HasRestriction(allowed, CombatRestriction.CannotBlock));
        Assert.Equal(0, WarmTotal(() => fx.HasRestriction(allowed, CombatRestriction.CannotBlock)));
        lockdown.AttachTo(otherAttacker);

        Assert.NotNull(fx.ForbiddenBlock(attacker, refused));
        Assert.Null(fx.ForbiddenBlock(attacker, allowed));
        Assert.Null(fx.ForbiddenBlock(otherAttacker, refused));
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(attacker, refused) is not null));
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(attacker, allowed) is not null));
        Assert.Equal(controlAllowed, WarmTotal(() => BlockLegality.CanBlock(allowed, attacker, fx)));
        Assert.True(WarmTotal(() => BlockLegality.CanBlock(refused, attacker, fx)) <= controlRefused);

        aura.AttachTo(otherAttacker);
        Assert.Null(fx.ForbiddenBlock(attacker, refused));
        Assert.NotNull(fx.ForbiddenBlock(otherAttacker, refused));
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(otherAttacker, refused) is not null));
    }

    [Fact]
    public void APrintedGroupRuleAddsNoBytesToAWarmPair()
    {
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var otherAttacker = (Permanent)game.Place(game.Carol, "Hill Giant");
        var flying = (Permanent)game.Place(game.Bob, "Serra Angel");
        var ground = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var control = WarmTotal(() => BlockLegality.CanBlock(ground, attacker, effects));
        var controlFlying = WarmTotal(() => BlockLegality.CanBlock(flying, attacker, effects));
        var bower = (Permanent)game.Place(game.Alice, "Bower Passage");
        Assert.NotNull(effects.ForbiddenBlock(attacker, flying));
        Assert.Null(effects.ForbiddenBlock(otherAttacker, flying));
        Assert.Null(effects.ForbiddenBlock(attacker, ground));
        Assert.Equal(0, WarmTotal(() => effects.ForbiddenBlock(attacker, flying) is not null));
        Assert.Equal(0, WarmTotal(() => effects.ForbiddenBlock(otherAttacker, flying) is not null));
        Assert.Equal(0, WarmTotal(() => effects.ForbiddenBlock(attacker, ground) is not null));
        Assert.Equal(control, WarmTotal(() => BlockLegality.CanBlock(ground, attacker, effects)));
        Assert.True(WarmTotal(() => BlockLegality.CanBlock(flying, attacker, effects)) <= controlFlying);

        effects.Register(ControlEffects.Gain(bower, game.Carol));
        Assert.Null(effects.ForbiddenBlock(attacker, flying));
        Assert.NotNull(effects.ForbiddenBlock(otherAttacker, flying));
        Assert.Equal(0, WarmTotal(() => effects.ForbiddenBlock(otherAttacker, flying) is not null));
    }

    [Theory]
    [InlineData("color", false)]
    [InlineData("keyword", false)]
    [InlineData("subtype", false)]
    [InlineData("power", false)]
    [InlineData("counters", false)]
    [InlineData("host", false)]
    [InlineData("attachments", false)]
    [InlineData("attachments", true)]
    public void SettledAffectedSideAndPlainRulesAllocateNothing(string shape, bool copyActive)
    {
        using var game = new TestGame();
        var fx = game.Services.Effects;
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var other = (Permanent)game.Place(game.Alice, "Memnite");
        var hit = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var miss = (Permanent)game.Place(game.Bob, "Memnite");
        var aura = (Permanent)game.Place(game.Bob, "Rancor");
        aura.AttachTo(hit);
        var equipment = (Permanent)game.Place(game.Bob, "Bonesplitter");
        equipment.AttachTo(hit);
        var source = shape == "host" ? equipment : (Permanent)game.Place(game.Alice, "Mountain");
        fx.Register(AbilityEffects.Grant(hit, "Flying"));
        CountersService.Add(hit, CounterType.Stun, 1);
        if (copyActive) CopyEffects.RegisterCopy(fx, other, attacker);

        var filter = shape switch
        {
            "color" or "host" => ObjectFilter.Is(ManaColor.Green),
            "keyword" => ObjectFilter.HasKeyword("Flying"),
            "subtype" => ObjectFilter.Is(CardSubtype.Beast),
            "power" => ObjectFilter.PowerAtLeast(2),
            "counters" => ObjectFilter.HasCounters(),
            _ => ObjectFilter.Enchanted,
        };
        var host = shape == "host" ? Selector.AttachedToMatching(filter) : Selector.Permanents(filter);
        var plainHit = WarmTotal(() => BlockLegality.CanBlock(hit, attacker, fx));
        var plainMiss = WarmTotal(() => BlockLegality.CanBlock(miss, attacker, fx));
        var empty = WarmTotal(() => fx.ForbiddenBlock(attacker, hit) is not null);
        RuleEffects.CantBlockCreatures(host, ObjectFilter.Is(ManaColor.Red))
            .Materialize(new FrameBuildContext(source, 0, fx));
        Assert.NotNull(fx.ForbiddenBlock(attacker, hit));
        Assert.Null(fx.ForbiddenBlock(attacker, miss));
        Assert.Equal(0, empty);
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(attacker, hit) is not null));
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(attacker, miss) is not null));
        Assert.Equal(0, WarmTotal(() => fx.ForbiddenBlock(other, hit) is not null));
        Assert.True(WarmTotal(() => BlockLegality.CanBlock(hit, attacker, fx)) <= plainHit);
        Assert.Equal(plainMiss, WarmTotal(() => BlockLegality.CanBlock(miss, attacker, fx)));

        RuleEffects.StaticCombatRestrictions(host, CombatRestriction.CannotAttack, CombatRestriction.CannotBlock)
            .Materialize(new FrameBuildContext(source, 0, fx));
        Assert.True(fx.HasRestriction(hit, CombatRestriction.CannotBlock));
        Assert.False(fx.HasRestriction(miss, CombatRestriction.CannotBlock));
        Assert.Equal(0, WarmTotal(() => fx.HasRestriction(hit, CombatRestriction.CannotBlock)));
        Assert.Equal(0, WarmTotal(() => fx.HasRestriction(miss, CombatRestriction.CannotBlock)));
        Assert.True(WarmTotal(() => BlockLegality.CanBlock(hit, attacker, fx)) <= plainHit);

        // The first read after invalidation can refresh characteristics. A warm read is still free.
        aura.AttachTo(miss);
        Assert.Equal(0, WarmTotal(() => fx.HasRestriction(miss, CombatRestriction.CannotBlock)));
        output.WriteLine($"{shape}, copy={copyActive}: 0 B added by either rule over {Checks} checks; control {plainHit}/{plainMiss} bytes");
    }

    private static long WarmTotal(Func<bool> check)
    {
        var smallest = long.MaxValue;
        for (var pass = 0; pass < 10; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Checks; i++) _ = check();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (pass >= 5) smallest = Math.Min(smallest, allocated);
        }
        return smallest;
    }

    /// <summary>One rule, the creature it is put on, a blocker it refuses and a blocker it allows.</summary>
    public static TheoryData<string> Shapes() =>
    [
        "power", "greater power", "color", "keyword", "keyword of two", "subtype", "type", "supertype", "token", "complement",
        "union",
    ];

    private static (ObjectFilter Filter, string Refused, string Allowed) Shape(string shape) => shape switch
    {
        "power" => (ObjectFilter.PowerAtMost(2), "Grizzly Bears", "Hill Giant"),
        "greater power" => (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerGreaterThanSource, "Serra Angel", "Grizzly Bears"),
        "color" => (ObjectFilter.Is(ManaColor.Green), "Grizzly Bears", "Hill Giant"),
        "keyword" => (ObjectFilter.HasKeyword("Flying"), "Serra Angel", "Grizzly Bears"),
        "keyword of two" => (ObjectFilter.HasKeyword("Flying") | ObjectFilter.HasKeyword("Reach"), "Serra Angel", "Grizzly Bears"),
        "subtype" => (ObjectFilter.Is(CardSubtype.Wall), "Wall of Stone", "Grizzly Bears"),
        "type" => (ObjectFilter.Is(CardType.Artifact), "Juggernaut", "Grizzly Bears"),
        "supertype" => (ObjectFilter.Is(CardSupertype.Legendary), "Questing Beast", "Grizzly Bears"),
        "token" => (ObjectFilter.Token, "Token Bears", "Grizzly Bears"),
        "complement" => (!ObjectFilter.Is(ManaColor.Red), "Grizzly Bears", "Hill Giant"),
        "union" => (ObjectFilter.Is(ManaColor.Black) | ObjectFilter.Is(ManaColor.Green), "Grizzly Bears", "Hill Giant"),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    private sealed class Board : IDisposable
    {
        public readonly TestGame Game = new();
        public Permanent Attacker = null!;
        public Permanent Refused = null!;
        public Permanent Allowed = null!;
        public Permanent Bystander = null!;

        public static Board Of(string shape, bool withRule, int bystanders = 8)
        {
            var (filter, refused, allowed) = Shape(shape);
            var board = new Board();
            var game = board.Game;
            // A plain attacker of power 3 (greater power reads it), and, besides it, the creatures that carry rules that
            // are about other creatures: the check of one pair walks past every rule in play.
            board.Attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
            board.Bystander = (Permanent)game.Place(game.Alice, "Memnite");
            board.Refused = Place(game, refused);
            board.Allowed = Place(game, allowed);
            if (withRule)
            {
                Give(game, board.Attacker, filter);
                for (var i = 0; i < bystanders; i++) Give(game, (Permanent)game.Place(game.Alice, "Ornithopter"), filter);
            }
            return board;
        }

        private static Permanent Place(TestGame game, string name)
        {
            // A token made from a spec, not a copy: a copy effect in play makes every read of an ability list cost more, which is
            // not what a pair rule adds.
            return name != "Token Bears" ? (Permanent)game.Place(game.Bob, name)
                : TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, Subtypes: [CardSubtype.Bear], Colors: [ManaColor.Green]),
                    game.Bob, game.Services.Zones);
        }

        private static void Give(TestGame game, Permanent creature, ObjectFilter filter) =>
            RuleEffects.CantBeBlockedBy(Selector.Source, filter)
                .Materialize(new FrameBuildContext(creature, 0, game.Services.Effects));

        public void Dispose() => Game.Dispose();
    }

    /// <summary>Bytes a warm call allocates, the smallest of several passes.</summary>
    private static long BytesPerCall(Func<bool> call)
    {
        for (var i = 0; i < 256; i++) _ = call();
        var best = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Checks; i++) _ = call();
            best = Math.Min(best, (GC.GetAllocatedBytesForCurrentThread() - before) / Checks);
        }
        return best;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadingAnAttackRuleAllocatesNothing(bool dependsOnDefender)
    {
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var unrelated = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Island");
        ObjectFilter filter = ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island));
        if (dependsOnDefender) filter = ObjectFilter.For(PlayerRef.DefendingPlayer, filter);
        RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, !filter)
            .Materialize(new FrameBuildContext(attacker, 0, effects));

        var allowed = dependsOnDefender ? game.Bob : game.Carol;
        if (!dependsOnDefender)
            Assert.NotNull(effects.ForbiddenAttack(attacker, allowed));
        else
            Assert.Null(effects.ForbiddenAttack(attacker, allowed));
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Carol));
        Assert.Null(effects.ForbiddenAttack(unrelated, game.Carol));
        var refusedBytes = BytesPerCall(() => effects.ForbiddenAttack(attacker, game.Carol) is not null);
        var unrelatedBytes = BytesPerCall(() => effects.ForbiddenAttack(unrelated, game.Carol) is not null);
        if (!dependsOnDefender) game.Place(game.Alice, "Island");
        Assert.Null(effects.ForbiddenAttack(attacker, allowed));
        var allowedBytes = BytesPerCall(() => effects.ForbiddenAttack(attacker, allowed) is not null);
        Assert.Equal([0, 0, 0], [refusedBytes, allowedBytes, unrelatedBytes]);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void ReadingARuleAllocatesNothing(string shape)
    {
        using var board = Board.Of(shape, withRule: true);
        var effects = board.Game.Services.Effects;
        Assert.NotNull(effects.ForbiddenBlock(board.Attacker, board.Refused));
        Assert.Null(effects.ForbiddenBlock(board.Attacker, board.Allowed));
        var refused = BytesPerCall(() => effects.ForbiddenBlock(board.Attacker, board.Refused) is not null);
        var allowed = BytesPerCall(() => effects.ForbiddenBlock(board.Attacker, board.Allowed) is not null);
        var unrelated = BytesPerCall(() => effects.ForbiddenBlock(board.Bystander, board.Refused) is not null);
        output.WriteLine($"{shape}: refused {refused} B, allowed {allowed} B, an attacker with no rule {unrelated} B");
        Assert.Equal([0, 0, 0], [refused, allowed, unrelated]);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void ACheckedPairCostsWhatItCostsWithNoRuleInPlay(string shape)
    {
        using var ruled = Board.Of(shape, withRule: true);
        using var plain = Board.Of(shape, withRule: false);
        var fx = ruled.Game.Services.Effects;
        var plainFx = plain.Game.Services.Effects;
        var costs = new (string What, long With, long Without)[]
        {
            ("refused pair", BytesPerCall(() => BlockLegality.CanBlock(ruled.Refused, ruled.Attacker, fx)),
                BytesPerCall(() => BlockLegality.CanBlock(plain.Refused, plain.Attacker, plainFx))),
            ("allowed pair", BytesPerCall(() => BlockLegality.CanBlock(ruled.Allowed, ruled.Attacker, fx)),
                BytesPerCall(() => BlockLegality.CanBlock(plain.Allowed, plain.Attacker, plainFx))),
            ("pair of a creature with no rule", BytesPerCall(() => BlockLegality.CanBlock(ruled.Refused, ruled.Bystander, fx)),
                BytesPerCall(() => BlockLegality.CanBlock(plain.Refused, plain.Bystander, plainFx))),
        };
        foreach (var (what, with, without) in costs)
        {
            output.WriteLine($"{shape}, {what}: {with} B with the rule, {without} B without");
            Assert.True(with <= without, $"{shape}, {what}: {with} B with the rule against {without} B without it");
        }
    }

    // The offer asks the check for each pair: an army with a rule on each attacker that refuses nobody builds the same options
    // as one with no rule, so the bytes it allocates differ by the rule's reads alone.
    [Theory]
    [InlineData("power")]
    [InlineData("color")]
    [InlineData("keyword")]
    public void AnOfferForAnArmyWhoseEveryAttackerHasARuleCostsWhatAnArmyWithNoRuleCosts(string shape)
    {
        var filter = shape switch
        {
            "power" => ObjectFilter.PowerAtMost(-1),
            "color" => ObjectFilter.Is(ManaColor.White),
            _ => ObjectFilter.HasKeyword("Flying"),
        };
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var plain = Enumerable.Range(0, 16).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();
        var ruled = Enumerable.Range(0, 16).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();
        foreach (var attacker in ruled)
            RuleEffects.CantBeBlockedBy(Selector.Source, filter).Materialize(new FrameBuildContext(attacker, 0, effects));
        var blockers = Enumerable.Range(0, 16)
            .Select(i => (Permanent)game.Place(game.Bob, i % 2 == 0 ? "Hill Giant" : "Grizzly Bears")).ToArray();
        Assert.All(new BlockBoard(ruled, blockers, effects, null).Options, option => Assert.Equal(16, option.Attackers.Count));
        long Cost(Permanent[] army) => BytesPerCall(() => new BlockBoard(army, blockers, effects, null).Options.Count > 0);
        var withRules = Cost(ruled);
        var withoutRules = Cost(plain);
        output.WriteLine($"{shape}: offer of 16 attackers against 16 blockers: {withRules} B with a rule on each, {withoutRules} B without");
        // Run alone the two are equal (426232 B each); in a run of the whole suite the ruled army has shown 41 and 88 B more over a
        // whole offer of 256 pairs, with other tests keeping the compiler busy. The bound is 0.1 % of the offer, 1.7 B a pair: a
        // cost of 40 B a pair, as the one this item removed, would be 2.4 %.
        Assert.True(withRules <= withoutRules + withoutRules / 1000, $"{shape}: {withRules} B with a rule on each attacker against {withoutRules} B without");
    }

    // ---- conditional restrictions (Majik-Gaming/majik#6269): each condition node, true and false ----

    public static TheoryData<string> ConditionShapes() =>
    [
        "max speed", "you control", "you control another", "you control none", "at least two", "equipped", "enchanted",
        "power at least", "counters", "attacking alone", "keyword", "color", "supertype", "untapped land",
        "poisoned", "monarch", "on the battlefield", "either", "one one", "enchanted permanent",
    ];

    // The filter of each condition node (ConditionDef.AsFilter), and the reads LiveDefinition settles at a declaration.
    private static ObjectFilter Condition(string shape) => shape switch
    {
        "max speed" => ObjectFilter.YouHaveMaxSpeed,
        "you control" => ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Vampire)),
        "you control another" => ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other),
        "you control none" => !ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
        "at least two" => ObjectFilter.YouControlAtLeast(2, ObjectFilter.Is(CardType.Artifact)),
        "equipped" => ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Equipment)),
        "enchanted" => ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura)),
        "power at least" => ObjectFilter.PowerAtLeast(3),
        "counters" => ObjectFilter.HasCounters(Majik.Core.Counters.CounterType.PlusOnePlusOne, 2),
        "attacking alone" => new ObjectFilter.IsAttackingAlone(),
        "keyword" => ObjectFilter.YouControlA(ObjectFilter.HasKeyword("Flying")),
        "color" => ObjectFilter.YouControlA(ObjectFilter.Is(ManaColor.White)),
        "supertype" => ObjectFilter.YouControlA(ObjectFilter.Is(CardSupertype.Legendary)),
        "untapped land" => ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Land) & !ObjectFilter.Tapped),
        "poisoned" => ObjectFilter.YouArePoisoned,
        "monarch" => ObjectFilter.YouAreTheMonarch,
        "on the battlefield" => ObjectFilter.OnTheBattlefield(ObjectFilter.Is(CardSubtype.Mountain)),
        "either" => ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Knight) | ObjectFilter.Is(CardSubtype.Soldier)),
        "one one" => ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Creature) & new ObjectFilter.ExactPt(1, 1)),
        "enchanted permanent" => ObjectFilter.YouControlA(
            ObjectFilter.Is(CardType.Enchantment) | ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura))),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    private static void Forbid(TestGame game, Permanent creature, ObjectFilter when, CombatRestriction what) =>
        RuleEffects.StaticCombatRestrictions(Selector.SourceMatching(when), what)
            .Materialize(new FrameBuildContext(creature, 0, game.Services.Effects));

    // What makes each condition true, on one side: enough of the named permanents, or the state of the creature itself.
    private static void MakeTrue(TestGame game, Majik.Core.Players.Player player, Permanent creature, string shape)
    {
        using var scope = game.Game.EnterScope();
        switch (shape)
        {
            case "max speed":
                typeof(Majik.Core.Players.Player).GetProperty("Speed")!.SetValue(player, 4);
                break;
            case "you control": game.Place(player, "Vampire Nighthawk"); break;
            case "you control another": game.Place(player, "Hill Giant"); break;
            case "at least two": game.Place(player, "Ornithopter"); game.Place(player, "Ornithopter"); break;
            case "equipped": ((Permanent)game.Place(player, "Bonesplitter")).AttachTo(creature); break;
            case "enchanted": ((Permanent)game.Place(player, "Holy Strength")).AttachTo(creature); break;
            case "counters": creature.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 2); break;
            case "keyword": game.Place(player, "Serra Angel"); break;
            case "color": game.Place(player, "Savannah Lions"); break;
            case "supertype": game.Place(player, "Questing Beast"); break;
            case "untapped land": game.Place(player, "Forest"); break;
            case "poisoned": player.AddPoisonCounters(1, byEffect: false); break;
            case "monarch": Assert.True(game.Game.BecomeMonarch(player)); break;
            case "on the battlefield": game.Place(player, "Mountain"); break;
            case "either": game.Place(player, "Benalish Marshal"); break;
            case "one one": game.Place(player, "Llanowar Elves"); break;
            case "enchanted permanent": game.Place(player, "Glorious Anthem"); break;
        }

        game.Services.Effects.BumpGeneration();
    }

    [Theory]
    [MemberData(nameof(ConditionShapes))]
    public void AConditionalRuleAllocatesNothingForEachPair(string shape)
    {
        foreach (var made in new[] { false, true })
        {
            using var ruled = new TestGame();
            using var plain = new TestGame();
            (Permanent Attacker, Permanent Blocker) Stage(TestGame game, bool withRule)
            {
                var attacker = (Permanent)game.Place(game.Alice, "Memnite");
                var blocker = (Permanent)game.Place(game.Bob, "Memnite");
                for (var i = 0; i < 20; i++) { game.Place(game.Alice, "Grizzly Bears"); game.Place(game.Bob, "Grizzly Bears"); }
                if (made) { MakeTrue(game, game.Alice, attacker, shape); MakeTrue(game, game.Bob, blocker, shape); }
                if (withRule)
                {
                    Forbid(game, attacker, Condition(shape), CombatRestriction.CannotBeBlocked);
                    Forbid(game, blocker, Condition(shape), CombatRestriction.CannotBlock);
                }

                return (attacker, blocker);
            }

            var with = Stage(ruled, withRule: true);
            var without = Stage(plain, withRule: false);
            var fx = ruled.Services.Effects;
            var plainFx = plain.Services.Effects;
            var costs = new (string What, long With, long Without)[]
            {
                ("can't block", BytesPerCall(() => fx.HasRestriction(with.Blocker, CombatRestriction.CannotBlock)),
                    BytesPerCall(() => plainFx.HasRestriction(without.Blocker, CombatRestriction.CannotBlock))),
                ("can't be blocked", BytesPerCall(() => fx.HasRestriction(with.Attacker, CombatRestriction.CannotBeBlocked)),
                    BytesPerCall(() => plainFx.HasRestriction(without.Attacker, CombatRestriction.CannotBeBlocked))),
                ("pair", BytesPerCall(() => BlockLegality.CanBlock(with.Blocker, with.Attacker, fx)),
                    BytesPerCall(() => BlockLegality.CanBlock(without.Blocker, without.Attacker, plainFx))),
            };
            foreach (var (what, bytes, plainBytes) in costs)
            {
                output.WriteLine($"{shape} ({(made ? "true" : "false")}), {what}: {bytes} B with the rule, {plainBytes} B without");
                Assert.True(bytes <= plainBytes, $"{shape} ({made}), {what}: {bytes} B against {plainBytes} B");
            }
        }
    }

    // The attack question of each node (Majik-Gaming/majik#6279), true and false: a condition of the creature's own, and
    // the same one about the defending player, is read without a byte (CR 508.1c, 508.5).
    [Theory]
    [MemberData(nameof(ConditionShapes))]
    public void TheAttackQuestionOfAConditionAllocatesNothing(string shape)
    {
        foreach (var made in new[] { false, true })
        {
            using var game = new TestGame(carol: new(), dave: new());
            var fx = game.Services.Effects;
            var own = (Permanent)game.Place(game.Alice, "Memnite");
            var about = (Permanent)game.Place(game.Alice, "Memnite");
            for (var i = 0; i < 20; i++) { game.Place(game.Alice, "Grizzly Bears"); game.Place(game.Bob, "Grizzly Bears"); }
            if (made) { MakeTrue(game, game.Alice, own, shape); MakeTrue(game, game.Bob, about, shape); }
            using (game.Game.EnterScope())
            {
                Forbid(game, own, Condition(shape), CombatRestriction.CannotAttack);
                RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,
                        ObjectFilter.For(PlayerRef.DefendingPlayer, Condition(shape)))
                    .Materialize(new FrameBuildContext(about, 0, fx));
            }

            var ownBytes = BytesPerCall(() => fx.HasRestriction(own, CombatRestriction.CannotAttack));
            var aboutBytes = BytesPerCall(() => fx.ForbiddenAttack(about, game.Bob) is not null);
            output.WriteLine($"{shape} ({(made ? "true" : "false")}): own {ownBytes} B, about the defending player {aboutBytes} B");
            Assert.Equal([0, 0], [ownBytes, aboutBytes]);
        }
    }

    // The plan's armies (Majik-Gaming/majik#6191): 64 attackers against 64 blockers with a condition on every one, which
    // fails on each, so that the options are those of the army with no rule and the bytes differ by the rules' reads alone.
    [Theory]
    [InlineData("you control", 2)]
    [InlineData("color", 2)]
    [InlineData("you control another", 2)] // each creature leaves itself out of what is read once
    [InlineData("power at least", 128)] // about each creature itself, so never shared
    public void AnOfferForArmiesWithAConditionOnEveryCreatureCostsWhatArmiesWithNoRuleCost(string shape, int reads)
    {
        using var ruled = new TestGame();
        using var plain = new TestGame();
        (Permanent[] Attackers, Permanent[] Blockers) Armies(TestGame game, bool withRule)
        {
            var attackers = Enumerable.Range(0, 64).Select(_ => (Permanent)game.Place(game.Alice, "Memnite")).ToArray();
            var blockers = Enumerable.Range(0, 64).Select(_ => (Permanent)game.Place(game.Bob, "Memnite")).ToArray();
            if (withRule)
            {
                foreach (var attacker in attackers) Forbid(game, attacker, Condition(shape), CombatRestriction.CannotBeBlocked);
                foreach (var blocker in blockers) Forbid(game, blocker, Condition(shape), CombatRestriction.CannotBlock);
            }

            return (attackers, blockers);
        }

        var with = Armies(ruled, withRule: true);
        var without = Armies(plain, withRule: false);
        var fx = ruled.Services.Effects;
        var plainFx = plain.Services.Effects;
        var before = fx.RuleSelectorReads;
        Assert.All(new BlockBoard(with.Attackers, with.Blockers, fx, null).Options, option => Assert.Equal(64, option.Attackers.Count));
        Assert.Equal(reads, fx.RuleSelectorReads - before);

        static long Offers((Permanent[] Attackers, Permanent[] Blockers) army, ContinuousEffectsService effects)
        {
            _ = BytesPerOffer(army, effects, 20);
            return BytesPerOffer(army, effects, 100);
        }

        static long BytesPerOffer((Permanent[] Attackers, Permanent[] Blockers) army, ContinuousEffectsService effects, int offers)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < offers; i++) _ = new BlockBoard(army.Attackers, army.Blockers, effects, null).Options.Count;
            return (GC.GetAllocatedBytesForCurrentThread() - before) / offers;
        }

        var costly = Offers(with, fx);
        var free = Offers(without, plainFx);
        output.WriteLine($"{shape}: offer of 64 against 64: {costly} B with a rule on each; {free} B without");
        Assert.True(costly <= free + free / 1000, $"{shape}: {costly} B against {free} B");
    }
}
