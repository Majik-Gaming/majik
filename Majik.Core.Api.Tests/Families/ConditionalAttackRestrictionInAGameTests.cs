using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Majik-Gaming/majik#6279 — "can't attack unless / if C" on real cards: about the defending player (CR 508.1c, 508.5,
/// 802.3a) and about the creature's controller or the battlefield. Every question is asked of the offer and of the
/// declaration judge, which must agree, at two to four seats.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ConditionalAttackRestrictionInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static TestGame Table(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    private static AttackRequest Request(Player attacker)
    {
        var game = attacker.Game!;
        var effects = game.Services.Effects;
        return new(attacker, CombatDeclarationRules.EligibleAttackers(attacker, game.Players, effects), game.Players,
            effects, game.Services.AttackRestrictions);
    }

    private static CombatPlan Attack(Permanent creature, object defender) => new([new(creature, defender)]);

    /// <summary>The players the creature may attack. The offer and the judge must give the same answer for every player
    /// and planeswalker.</summary>
    private static Player[] Attackable(Permanent creature)
    {
        var you = creature.Controller!;
        var request = Request(you);
        var offered = request.Eligible.Contains(creature) ? request.DefendersFor(creature) : [];
        foreach (var defender in CombatDeclarationRules.LegalDefenders(you, you.Game!.Players))
            Assert.Equal(offered.Contains(defender), request.Check(Attack(creature, defender)) is null);
        return [.. offered.OfType<Player>()];
    }

    private static Player Other(TestGame game, Player one) => game.Players.First(p => !ReferenceEquals(p, one) && p != game.Alice);

    // ── The defending player controls something ─────────────────────────

    [Theory]
    [InlineData("Armored Galleon", "Island")]
    [InlineData("Deep-Sea Serpent", "Island")]
    [InlineData("Ethereal Whiskergill", "Island")]
    [InlineData("Hammerhead Shark", "Island")]
    [InlineData("Red Cliffs Armada", "Island")]
    [InlineData("Sea Monster", "Island")]
    [InlineData("Slipstream Eel", "Island")]
    [InlineData("Steam Frigate", "Island")]
    [InlineData("Wu Warship", "Island")]
    [InlineData("Zhou Yu, Chief Commander", "Island")]
    [InlineData("Lurking Green Dragon", "Storm Crow")]
    [InlineData("Godhunter Octopus", "Glorious Anthem")]
    [InlineData("Whimwader", "Merfolk of the Pearl Trident")]
    [InlineData("Bog Serpent", "Swamp")]
    [InlineData("Dandân", "Island")]
    [InlineData("Dreamwinder", "Island")]
    [InlineData("Floodchaser", "Island")]
    [InlineData("Giant Shark", "Island")]
    [InlineData("Goblin Rock Sled", "Mountain")]
    [InlineData("Gorilla Pack", "Forest")]
    [InlineData("Island Fish Jasconius", "Island")]
    [InlineData("Kukemssa Serpent", "Island")]
    [InlineData("Manta Ray", "Island")]
    [InlineData("Marjhan", "Island")]
    [InlineData("Merchant Ship", "Island")]
    [InlineData("Pirate Ship", "Island")]
    [InlineData("Ronom Serpent", "Snow-Covered Island")]
    [InlineData("Sea Serpent", "Island")]
    [InlineData("Sealock Monster", "Island")]
    [InlineData("Serpent of the Endless Sea", "Island")]
    [InlineData("Slipstream Serpent", "Island")]
    [InlineData("Vodalian Knights", "Island")]
    [InlineData("Vodalian Serpent", "Island")]
    public void OnlyTheDefenderWhoHasItMayBeAttacked(string card, string enabler)
    {
        foreach (var seats in new[] { 2, 3, 4 })
        {
            using var game = Table(seats);
            var creature = Put(game, game.Alice, card);
            // Its own controller's permanent is not the defending player's (CR 109.5).
            var own = Put(game, game.Alice, enabler);
            Assert.Empty(Attackable(creature));
            var target = game.Players[^1];
            var has = Put(game, target, enabler);
            Assert.Equal([target], Attackable(creature));
            game.Leave(has, ZoneType.Graveyard);
            Assert.Empty(Attackable(creature));
            _ = own;
        }
    }

    // CR 508.1c: "if defending player controls an untapped X" forbids that player only, and tapping it lifts it.
    [Theory]
    [InlineData("Branded Brawlers", "Forest", null)]
    [InlineData("Veteran Brawlers", "Forest", null)]
    [InlineData("Goblin Mutant", "Hill Giant", "Grizzly Bears")]
    [InlineData("Orgg", "Hill Giant", "Grizzly Bears")]
    [InlineData("Mogg Jailer", "Grizzly Bears", "Hill Giant")]
    public void OnlyTheDefenderWithAnUntappedOneIsForbidden(string card, string blocker, string? harmless)
    {
        foreach (var seats in new[] { 2, 3, 4 })
        {
            using var game = Table(seats);
            var creature = Put(game, game.Alice, card);
            var others = game.Players.Where(p => p != game.Alice).ToArray();
            Put(game, game.Alice, blocker);
            Assert.Equal(others, Attackable(creature));
            var guarded = others[0];
            var permanent = Put(game, guarded, blocker);
            Assert.Equal(others[1..], Attackable(creature));
            using (game.Game.EnterScope()) permanent.Tap();
            Assert.Equal(others, Attackable(creature));
            using (game.Game.EnterScope()) permanent.Untap();
            Assert.Equal(others[1..], Attackable(creature));
            game.Leave(permanent, ZoneType.Graveyard);
            // A creature the words don't name forbids nothing.
            if (harmless is not null) Put(game, guarded, harmless);
            Assert.Equal(others, Attackable(creature));
        }
    }

    // CR 508.1c, 509.1b, 613.4: the same current power matters in both directions.
    [Theory]
    [InlineData("Goblin Mutant")]
    [InlineData("Orgg")]
    public void OnlyTheAttackRestrictionCaresWhetherTheCreatureIsTapped(string name)
    {
        using var game = new TestGame();
        var giant = Put(game, game.Alice, name);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        Assert.Equal([game.Bob], Attackable(giant));
        Assert.True(BlockingPairInAGameTests.Allowed(game, bears, giant));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bears, 1, 0));
        Assert.Empty(Attackable(giant));
        Assert.False(BlockingPairInAGameTests.Allowed(game, bears, giant));
        using (game.Game.EnterScope()) bears.Tap();
        Assert.Equal([game.Bob], Attackable(giant));
        Assert.False(BlockingPairInAGameTests.Allowed(game, bears, giant));
    }

    [Theory]
    [InlineData("Branded Brawlers")]
    [InlineData("Veteran Brawlers")]
    public void BrawlersReadDifferentPlayersLandsForAttackingAndBlocking(string name)
    {
        using var game = new TestGame();
        var brawlers = Put(game, game.Alice, name);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var mine = Put(game, game.Alice, "Forest");
        Assert.Equal([game.Bob], Attackable(brawlers));
        Assert.False(BlockingPairInAGameTests.Allowed(game, bears, brawlers));
        using (game.Game.EnterScope()) mine.Tap();
        Put(game, game.Bob, "Island");
        Assert.Empty(Attackable(brawlers));
        Assert.True(BlockingPairInAGameTests.Allowed(game, bears, brawlers));
    }

    // CR 508.1c, 122.1f: one poison counter is enough, and only the defending player's counts.
    [Fact]
    public void ChainedThroatseekerAttacksOnlyAPoisonedPlayer()
    {
        foreach (var seats in new[] { 2, 3, 4 })
        {
            using var game = Table(seats);
            var creature = Put(game, game.Alice, "Chained Throatseeker");
            game.Alice.AddPoisonCounters(1, byEffect: false);
            Assert.Empty(Attackable(creature));
            var poisoned = game.Players[^1];
            poisoned.AddPoisonCounters(1, byEffect: false);
            Assert.Equal([poisoned], Attackable(creature));
        }
    }

    // CR 726: the monarch is one player, and the answer follows the crown.
    [Fact]
    public void CrownHunterHirelingAttacksOnlyTheMonarch()
    {
        foreach (var seats in new[] { 2, 3, 4 })
        {
            using var game = Table(seats);
            var creature = Put(game, game.Alice, "Crown-Hunter Hireling");
            Assert.Empty(Attackable(creature));
            using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(game.Alice));
            Assert.Empty(Attackable(creature));
            var king = game.Players[^1];
            using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(king));
            Assert.Equal([king], Attackable(creature));
            if (seats > 2)
            {
                var usurper = game.Players[1];
                using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(usurper));
                Assert.Equal([usurper], Attackable(creature));
            }
        }
    }

    // CR 305.7, 613.1d: "an Island" is the land type: a dual land, a land an effect made one and an animated one count;
    // a land that lost the type does not.
    [Fact]
    public void AnIslandIsTheLandTypeAsItIsNow()
    {
        using var game = new TestGame(carol: new());
        var monster = Put(game, game.Alice, "Sea Monster");
        var dual = Put(game, game.Bob, "Tropical Island");
        Assert.Equal([game.Bob], Attackable(monster));
        var effects = game.Services.Effects;
        // Blood Moon makes a nonbasic land a Mountain and nothing else (CR 305.7).
        var moon = Put(game, game.Alice, "Blood Moon");
        Assert.Empty(Attackable(monster));
        game.Leave(moon, ZoneType.Graveyard);
        Assert.Equal([game.Bob], Attackable(monster));
        game.Leave(dual, ZoneType.Graveyard);
        var forest = Put(game, game.Carol, "Forest");
        Assert.Empty(Attackable(monster));
        effects.Register(TypeEffects.AddSubtype(forest, CardSubtype.Island));
        Assert.Equal([game.Carol], Attackable(monster));

        // An animated Island is still an Island.
        using (game.Game.EnterScope())
            TypeEffects.RegisterLandAnimation(effects, forest, subtype: null, basePower: 2, baseToughness: 2, grantsHaste: false);
        Assert.Equal([game.Carol], Attackable(monster));
    }

    // CR 508.1c, 613.11: "there is a Mountain on the battlefield" is any player's.
    [Fact]
    public void GlacialCrasherNeedsAnyMountain()
    {
        foreach (var seats in new[] { 2, 3, 4 })
        {
            using var game = Table(seats);
            var crasher = Put(game, game.Alice, "Glacial Crasher");
            var others = game.Players.Where(p => p != game.Alice).ToArray();
            Assert.Empty(Attackable(crasher));
            var mountain = Put(game, others[^1], "Mountain");
            Assert.Equal(others, Attackable(crasher));
            game.Leave(mountain, ZoneType.Graveyard);
            Put(game, game.Alice, "Mountain");
            Assert.Equal(others, Attackable(crasher));
        }
    }

    // "There's another creature on the battlefield": anyone's, and Shauku itself is not another.
    [Fact]
    public void ShaukuIsStoppedByAnyOtherCreature()
    {
        foreach (var seats in new[] { 2, 3 })
        {
            using var game = Table(seats);
            var shauku = Put(game, game.Alice, "Shauku, Endbringer");
            var others = game.Players.Where(p => p != game.Alice).ToArray();
            Assert.Equal(others, Attackable(shauku));
            var theirs = Put(game, others[^1], "Grizzly Bears");
            Assert.Empty(Attackable(shauku));
            game.Leave(theirs, ZoneType.Graveyard);
            var mine = Put(game, game.Alice, "Grizzly Bears");
            Assert.Empty(Attackable(shauku));
            game.Leave(mine, ZoneType.Graveyard);
            Assert.Equal(others, Attackable(shauku));
        }
    }

    // ── What the creature's controller has ──────────────────────────────

    [Theory]
    [InlineData("Desperate Castaways", "Ornithopter", false)]
    [InlineData("Mouser Mark III", "Ornithopter", false)]
    [InlineData("Steelclad Serpent", "Ornithopter", false)]
    [InlineData("War Falcon", "Benalish Knight", false)]
    [InlineData("War Falcon", "Benalish Infantry", false)]
    [InlineData("Warden of the Chained", "Craw Wurm", false)]
    [InlineData("Lambholt Pacifist // Lambholt Butcher", "Craw Wurm", false)]
    [InlineData("Lovestruck Beast // Heart's Desire", "Raging Goblin", false)]
    public void TheControllersOwnEnablerAllowsTheAttack(string card, string enabler, bool alone)
    {
        foreach (var seats in new[] { 2, 3 })
        {
            using var game = Table(seats);
            var creature = Put(game, game.Alice, card);
            var others = game.Players.Where(p => p != game.Alice).ToArray();
            Assert.Empty(Attackable(creature));
            Put(game, others[0], enabler);
            Assert.Empty(Attackable(creature));
            var mine = Put(game, game.Alice, enabler);
            Assert.Equal(others, Attackable(creature));
            game.Leave(mine, ZoneType.Graveyard);
            Assert.Empty(Attackable(creature));
            _ = alone;
        }
    }

    // CR 208.1, 613.4: "a 1/1 creature" is the current power and toughness, and an animated land that is not printed as a
    // creature counts.
    [Fact]
    public void LovestruckBeastCountsAnAnimatedOneOne()
    {
        using var game = new TestGame();
        var beast = Put(game, game.Alice, "Lovestruck Beast // Heart's Desire");
        var forest = Put(game, game.Alice, "Forest");
        using (game.Game.EnterScope())
            TypeEffects.RegisterLandAnimation(game.Services.Effects, forest, subtype: null, basePower: 1, baseToughness: 1,
                grantsHaste: false);
        Assert.Equal([game.Bob], Attackable(beast));
        forest.Counters.Add(Counters.CounterType.PlusOnePlusOne);
        Assert.Empty(Attackable(beast));
    }

    // CR 613.1f: the rule is an ability of the creature, gone with its abilities, and back with them.
    [Theory]
    [InlineData("Sea Monster")]
    [InlineData("Lovestruck Beast // Heart's Desire")]
    [InlineData("Orgg")]
    public void TheRuleIsLostWithTheAbilities(string card)
    {
        using var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, card);
        Put(game, game.Bob, "Hill Giant");
        var allowed = card == "Orgg" ? new[] { game.Carol } : [];
        Assert.Equal(allowed, Attackable(creature));
        var loss = AbilityEffects.LoseAll(creature);
        game.Services.Effects.Register(loss);
        Assert.Equal([game.Bob, game.Carol], Attackable(creature));
        game.Services.Effects.Unregister(loss);
        Assert.Equal(allowed, Attackable(creature));
    }

    // CR 109.5, 613.1b, 707.2: under a new controller the words are about them; a copy has its own rule.
    [Fact]
    public async Task YouAndTheDefendingPlayerFollowTheControllerAndACopy()
    {
        using var game = new TestGame(carol: new());
        var castaways = Put(game, game.Alice, "Desperate Castaways");
        var monster = Put(game, game.Alice, "Sea Monster");
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Carol, "Island");
        Assert.Equal([game.Bob, game.Carol], Attackable(castaways));
        Assert.Equal([game.Carol], Attackable(monster));

        game.Script(game.Alice).QueueFromPile(monster);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        copy.ClearSummoningSickness();
        Assert.Equal([game.Carol], Attackable(copy));

        game.Services.Effects.Register(ControlEffects.Gain(castaways, game.Carol));
        game.Services.Effects.Register(ControlEffects.Gain(monster, game.Carol));
        castaways.ClearSummoningSickness();
        monster.ClearSummoningSickness();
        Assert.Empty(Attackable(castaways));
        Assert.Empty(Attackable(monster));
        game.Place(game.Carol, "Ornithopter");
        game.Place(game.Alice, "Island");
        Assert.Equal([game.Alice, game.Bob], Attackable(castaways));
        Assert.Equal([game.Alice], Attackable(monster));
    }

    // CR 508.1c, 506.4a: the rule is checked as attackers are declared; a change afterwards removes no attacker.
    [Fact]
    public async Task AnIslandThatLeavesAfterAttackersDoesNotRemoveTheAttacker()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var monster = Put(game, game.Alice, "Sea Monster");
        var island = Put(game, game.Carol, "Island");
        var gone = false;
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ =>
        {
            gone = true;
            game.Services.Zones.MoveCard(island, ZoneType.Battlefield, ZoneType.Graveyard);
        });
        game.Script(game.Alice).QueueAttackers(Attack(monster, game.Carol));

        await game.RunTurnAsync(game.Alice);

        Assert.True(gone);
        Assert.Equal(14, game.Carol.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 508.1c, 508.1g-j: the artifact that pays the tax was judged before the payment (508.1c comes first).
    [Fact]
    public async Task TheArtifactThatAllowsTheAttackMayPayItsTax()
    {
        using var game = new TestGame();
        var castaways = Put(game, game.Alice, "Desperate Castaways");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var wastes = game.Place(game.Alice, "Wastes");
        game.Enter(game.Bob, "Ghostly Prison");
        await game.ResolveAsync();
        Assert.Empty(Request(game.Alice).Eligible);
        var treasure = game.Place(game.Alice, TokenFactory.CreateTreasure(game.Alice));
        game.Script(game.Alice).QueueAttackers(Attack(castaways, game.Bob));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueManaFrom(wastes, treasure);

        await game.RunTurnAsync(game.Alice);

        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    // CR 508.1d, 701.15b: goaded, Sea Monster attacks the only player with an Island; with no Island anywhere it stays home.
    [Fact]
    public void AGoadedSeaMonsterGoesWhereItMayAttackAndStaysHomeOtherwise()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var monster = Put(game, game.Alice, "Sea Monster");
        var effects = game.Services.Effects;
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(game.Bob, monster));
        Assert.Empty(Attackable(monster));
        Assert.Null(Request(game.Alice).Check(CombatPlan.None));

        game.Place(game.Players[3], "Island");
        var request = Request(game.Alice);
        Assert.Contains("508.1d", request.Check(CombatPlan.None));
        Assert.Null(request.Check(Attack(monster, game.Players[3])));
        Assert.Equal(Attack(monster, game.Players[3]).Attackers, request.Repair(CombatPlan.None).Attackers);
    }

    // CR 508.1c-d, 701.15b: enumerate every declaration, including staying home (seat 0).
    // Bob goaded both creatures. Each attack satisfies one requirement, plus one if it is against someone else.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void MaximumAndRepairAgreeWithEnumeration(int seats)
    {
        for (var mask = 0; mask < 1 << (seats - 1); mask++)
        {
            using var game = Table(seats);
            var monster = Put(game, game.Alice, "Sea Monster");
            var brawlers = Put(game, game.Alice, "Branded Brawlers");
            bool HasIsland(int seat) => (mask & (1 << (seat - 1))) != 0;
            for (var seat = 1; seat < seats; seat++)
                if (HasIsland(seat)) Put(game, game.Players[seat], "Island");
            using (game.Game.EnterScope())
            {
                Assert.True(game.Game.Goad(game.Bob, monster));
                Assert.True(game.Game.Goad(game.Bob, brawlers));
            }

            var request = Request(game.Alice);
            static int Score(int seat) => seat == 0 ? 0 : seat == 1 ? 1 : 2;
            var choices = Enumerable.Range(0, seats);
            var plans = (from m in choices from b in choices
                         select (Monster: m, Brawlers: b, Score: (m == 0 || HasIsland(m)) && (b == 0 || !HasIsland(b))
                             ? Score(m) + Score(b) : -1)).ToArray();
            var best = plans.Max(p => p.Score);
            Assert.Equal(best, request.RequirementsToObey);
            foreach (var (m, b, score) in plans)
            {
                var attacks = new List<AttackerDeclaration>();
                if (m != 0) attacks.Add(new(monster, game.Players[m]));
                if (b != 0) attacks.Add(new(brawlers, game.Players[b]));
                var plan = new CombatPlan(attacks);
                Assert.Equal(score == best, request.Check(plan) is null);
                Assert.Null(request.Check(request.Repair(plan)));
            }
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task BotsSplitAnAttackAcrossTheOnlyLegalDefenders(int seats)
    {
        using var game = Table(seats);
        var monster = Put(game, game.Alice, "Sea Monster");
        var brawlers = Put(game, game.Alice, "Veteran Brawlers");
        Put(game, game.Bob, "Island");
        if (seats == 4) Put(game, game.Players[3], "Forest");
        game.Bob.LoseLife(19);
        game.Carol.LoseLife(19);
        var request = Request(game.Alice);
        var context = game.Context().Declaring(request);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 6279));
        foreach (var plan in new[]
        {
            await bot.DeclareAttackersAsync(context, request.Eligible),
            await new HeuristicBotAgent().DeclareAttackersAsync(context, request.Eligible),
            request.Repair(new CombatPlan([new(monster, game.Bob), new(brawlers, game.Bob)])),
        })
        {
            Assert.Null(request.Check(plan));
            Assert.Contains(new AttackerDeclaration(monster, game.Bob), plan.Attackers);
            Assert.Contains(new AttackerDeclaration(brawlers, game.Carol), plan.Attackers);
        }
    }

    [Fact]
    public async Task SavedAttackPromptReplaysBothDefenderLists()
    {
        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6279));
            return LiveTable.Create(new Seat(Battlefield: ["Sea Monster", "Branded Brawlers"]),
                new Seat(Battlefield: ["Island"]), new Seat()).Facade;
        }

        static void CheckOffer(GameFacade game, PromptDto prompt)
        {
            Assert.Equal(2, prompt.AttackOptions!.Count);
            foreach (var option in prompt.AttackOptions)
            {
                var name = game.Alice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == option.AttackerId).Name;
                Assert.Equal([name == "Sea Monster" ? game.Bob.Id : game.Seats[2].Id], option.DefenderIds);
            }
        }

        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(6279));
        PromptDto prompt;
        while ((prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).AttackOptions is null)
            await original.SubmitAsync(SnapshotReplayTests.NextCommand(original, prompt) with { PlayerId = prompt.PlayerId });
        CheckOffer(original, prompt);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: f =>
            f.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        do { prompt = await restored.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (prompt.AttackOptions is null);
        CheckOffer(replay, prompt);
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
    }

    // CR 508.1c: the words of a refusal name the printed condition, about the defending player and about "you".
    [Theory]
    [InlineData("Sea Monster", "the defending player controls a permanent that is an Island", "unless")]
    [InlineData("Bog Serpent", "the defending player controls a permanent that is a Swamp", "unless")]
    [InlineData("Orgg", "the defending player controls a creature that is untapped and has power 3 or greater", "if")]
    [InlineData("Mogg Jailer", "the defending player controls a creature that is untapped and has power 2 or less", "if")]
    [InlineData("Branded Brawlers", "the defending player controls a permanent that is a land and is untapped", "if")]
    [InlineData("Chained Throatseeker", "the defending player is poisoned", "unless")]
    [InlineData("Crown-Hunter Hireling", "the defending player is the monarch", "unless")]
    [InlineData("Godhunter Octopus", "the defending player controls a permanent that is an enchantment or has an attached permanent that is an Aura", "unless")]
    [InlineData("Lurking Green Dragon", "the defending player controls a creature that has flying", "unless")]
    [InlineData("Ronom Serpent", "the defending player controls a permanent that is snow and is a land", "unless")]
    [InlineData("Whimwader", "the defending player controls a permanent that is blue", "unless")]
    [InlineData("Desperate Castaways", "you control a permanent that is an artifact", "unless")]
    [InlineData("Mouser Mark III", "you control another permanent that is an artifact", "unless")]
    [InlineData("War Falcon", "you control a permanent that is a Knight or is a Soldier", "unless")]
    [InlineData("Warden of the Chained", "you control another creature that has power 4 or greater", "unless")]
    [InlineData("Lovestruck Beast // Heart's Desire", "you control a creature that is 1/1", "unless")]
    [InlineData("Glacial Crasher", "there is a permanent that is a Mountain on the battlefield", "unless")]
    [InlineData("Slumbering Dragon", "the creature has 5 or more +1/+1 counters", "unless")]
    [InlineData("Bast, Panther Goddess", "you control 3 or more creatures", "unless")]
    [InlineData("Training Drone", "the creature is equipped", "unless")]
    [InlineData("Technodrome", "the creature has power 6 or greater", "unless")]
    public void ARefusalNamesTheCondition(string card, string words, string link)
    {
        using var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, card);
        // An untapped creature of each size and land for the "if" cards, so that Bob is refused.
        Put(game, game.Bob, "Hill Giant");
        Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Bob, "Wastes");
        var reason = Request(game.Alice).Check(Attack(creature, game.Bob));
        Assert.NotNull(reason);
        Assert.Contains($"{link} {words}", reason);
        Assert.Contains("508.1c", reason);
    }

    [Fact]
    public void ShaukusRefusalNamesAnotherCreature()
    {
        using var game = new TestGame();
        var shauku = Put(game, game.Alice, "Shauku, Endbringer");
        Put(game, game.Bob, "Grizzly Bears");
        Assert.Contains("if there is another permanent that is a creature on the battlefield",
            Request(game.Alice).Check(Attack(shauku, game.Bob)));
    }

    // CR 508.5: the defending player of a planeswalker is its controller, and of a battle its protector.
    [Fact]
    public async Task APlaneswalkerUsesItsControllerAndASiegeItsProtector()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var monster = Put(game, game.Alice, "Sea Monster");
        Put(game, game.Carol, "Island");
        var bobsWalker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        var carolsWalker = (Permanent)game.Place(game.Carol, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var bobsSiege = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        var carolsSiege = await game.EnterAsync(game.Bob, "Invasion of Gobakhan");

        var request = Request(game.Alice);
        Assert.Equal(3, request.DefendersFor(monster).Count);
        foreach (var allowed in new object[] { game.Carol, carolsWalker, carolsSiege })
        {
            Assert.Contains(allowed, request.DefendersFor(monster));
            Assert.Null(request.Check(Attack(monster, allowed)));
        }
        foreach (var refused in new object[] { game.Bob, bobsWalker, bobsSiege })
            Assert.Contains("508.1c", request.Check(Attack(monster, refused)));
    }

    // CR 708.2a, 708.8: no abilities face down, so no rule; turned up it holds again.
    [Theory]
    [InlineData("Sea Monster")]
    [InlineData("War Falcon")]
    public void AFaceDownCreatureHasNoRule(string card)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, card);
        Assert.Empty(Attackable(creature));
        creature.MarkFaceDown();
        Assert.Equal([game.Bob], Attackable(creature));
        creature.TurnFaceUp();
        Assert.Empty(Attackable(creature));
    }

    // CR 611.3a: a fork asks its own board, and the original's answer is not moved by the fork.
    [Fact]
    public void AForkGivesTheSameAnswerFromItsOwnBoard()
    {
        using var game = new TestGame(carol: new());
        var monster = Put(game, game.Alice, "Sea Monster");
        var throatseeker = Put(game, game.Alice, "Chained Throatseeker");
        var hireling = Put(game, game.Alice, "Crown-Hunter Hireling");
        var island = Put(game, game.Carol, "Island");
        using (game.Game.EnterScope())
        {
            game.Bob.AddPoisonCounters(1, byEffect: false);
            Assert.True(game.Game.BecomeMonarch(game.Carol));
        }

        var copy = GameStateCloner.Clone(game.Players);
        var forkAlice = copy.Players[0];
        string[] Answers(Player alice, IReadOnlyList<Player> players, params Permanent[] creatures) =>
        [.. creatures.Select(creature => string.Join(",", Request(alice).DefendersFor(creature).OfType<Player>()
            .Select(defender => players.ToList().IndexOf(defender))))];

        string[] expected = ["2", "1", "2"];
        Assert.Equal(expected, Answers(game.Alice, game.Players, monster, throatseeker, hireling));
        Permanent Forked(Permanent original) => (Permanent)copy.CardMap[original.InstanceId];
        Assert.Equal(expected, Answers(forkAlice, copy.Players, Forked(monster), Forked(throatseeker), Forked(hireling)));

        game.Services.Zones.MoveCard(island, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Equal(["", "1", "2"], Answers(game.Alice, game.Players, monster, throatseeker, hireling));
        Assert.Equal(expected, Answers(forkAlice, copy.Players, Forked(monster), Forked(throatseeker), Forked(hireling)));
    }

    // CR 508.1c: two restrictions are both obeyed. A creature that can't attack alone needs a second attacker, and one
    // that may attack nobody is not one.
    [Fact]
    public void ACreatureThatMayAttackNobodyIsNoCompanionForOneThatCantAttackAlone()
    {
        using var game = new TestGame(carol: new());
        var monster = Put(game, game.Alice, "Sea Monster");
        var flunkies = Put(game, game.Alice, "Mogg Flunkies");
        CombatPlan Both(Player monsterAt) => new([new(monster, monsterAt), new(flunkies, game.Bob)]);

        Assert.NotNull(Request(game.Alice).Check(Attack(flunkies, game.Bob)));
        Assert.NotNull(Request(game.Alice).Check(Both(game.Carol)));
        Put(game, game.Carol, "Island");
        Assert.Null(Request(game.Alice).Check(Both(game.Carol)));
        Assert.NotNull(Request(game.Alice).Check(Both(game.Bob)));
    }
}
