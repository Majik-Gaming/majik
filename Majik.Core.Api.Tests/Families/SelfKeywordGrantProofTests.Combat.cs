using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What each keyword the family grants does in a real combat once the activation of a real card has resolved
/// (CR 702.4, 702.7, 702.9, 702.10, 702.15, 702.17, 702.19, 702.20, 702.111). Each case also plays the card without the
/// activation, so a game that shows the rule by itself proves nothing about the grant.</summary>
public sealed partial class SelfKeywordGrantProofTests
{
    /// <summary>Alice's creature that has been on the battlefield since an earlier turn, given <paramref name="keyword"/> by its own
    /// activation when <paramref name="grant"/> is true.</summary>
    private static async Task<Permanent> Subject(TestGame game, string name, string keyword, bool grant)
    {
        var source = Table.Of(game).Put(name);
        CombatAbilities.HasKeyword(source, keyword).Should().BeFalse();
        if (grant)
        {
            await Activate(game, game.Alice, source, Reading(name, keyword));
            await game.ResolveAsync();
        }
        CombatAbilities.HasKeyword(source, keyword).Should().Be(grant);
        return source;
    }

    private static Permanent Put(TestGame game, Majik.Core.Players.Player player, string name) =>
        CombatKeywordLinesInAGameTests.Other(game, player, name);

    private static Task<CombatKeywordLinesInAGameTests.Fought> Fight(
        TestGame game, Majik.Core.Players.Player attacker, IReadOnlyList<Permanent> attackers,
        params (Permanent Blocker, Permanent Attacker)[] blocks) =>
        CombatKeywordLinesInAGameTests.Fight(game, attacker, attackers, blocks);

    /// <summary>CR 702.9b: a creature with flying can be blocked only by creatures with flying or reach.</summary>
    [Theory]
    [InlineData(false, "Grizzly Bears", true)]
    [InlineData(true, "Grizzly Bears", false)]
    [InlineData(true, "Giant Spider", true)]
    [ExpectsContainedFault]
    public async Task FlyingIsBlockedOnlyByFlyingOrReach(bool grant, string blockerName, bool blocks)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var golem = await Subject(game, "Cobalt Golem", "Flying", grant);
        var blocker = Put(game, game.Bob, blockerName);
        var fought = await Fight(game, game.Alice, [golem], (blocker, golem));
        fought.Blocked(blocker, golem).Should().Be(blocks);
        if (blocks) fought.Refused.Should().BeEmpty();
        else fought.Refused.Should().ContainSingle().Which.Should().Contain("can't block");
        fought.DealtBy(golem, game.Bob).Should().Be(blocks ? 0 : 2);
    }

    /// <summary>CR 702.17b: a creature with reach can block a creature with flying.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault]
    public async Task ReachCanBlockAFlyingAttacker(bool grant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var wall = await Subject(game, "Wall of Tanglecord", "Reach", grant);
        var crow = Put(game, game.Bob, "Storm Crow");
        var fought = await Fight(game, game.Bob, [crow], (wall, crow));
        fought.Blocked(wall, crow).Should().Be(grant);
        if (!grant) fought.Refused.Should().ContainSingle().Which.Should().Contain("can't block");
        fought.DealtBy(crow, game.Alice).Should().Be(grant ? 0 : 1);
    }

    /// <summary>CR 702.111b: a creature with menace can't be blocked except by two or more creatures.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [ExpectsContainedFault]
    public async Task MenaceNeedsTwoBlockers(bool grant, int blockers)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var nodorog = await Subject(game, "Gruul Nodorog", "Menace", grant);
        var memnites = Enumerable.Range(0, blockers).Select(_ => Put(game, game.Bob, "Memnite")).ToArray();
        var fought = await Fight(game, game.Alice, [nodorog], [.. memnites.Select(memnite => (memnite, nodorog))]);
        var allowed = !grant || blockers >= 2;
        fought.Blocks.Should().HaveCount(allowed ? blockers : 0);
        if (!allowed) fought.Refused.Should().NotBeEmpty();
        fought.DealtBy(nodorog, game.Bob).Should().Be(allowed ? 0 : 4);
    }

    /// <summary>CR 702.7b, 510.4: a creature with first strike deals its combat damage before creatures without it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstStrikeDealsDamageBeforeTheBlocker(bool grant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var wolf = await Subject(game, "Kessig Wolf", "First strike", grant); // 3/1
        var giant = Put(game, game.Bob, "Hill Giant");                        // 3/3
        var fought = await Fight(game, game.Alice, [wolf], (giant, wolf));
        fought.DealtBy(wolf, giant).Should().Be(3);
        fought.DealtBy(giant, wolf).Should().Be(grant ? 0 : 3);
        giant.Zone.Should().Be(ZoneType.Graveyard);
        wolf.Zone.Should().Be(grant ? ZoneType.Battlefield : ZoneType.Graveyard);
        fought.Damage.Single(hit => ReferenceEquals(hit.Source, wolf)).IsFirstStrike.Should().Be(grant);
    }

    /// <summary>CR 702.4b: a creature with double strike deals combat damage in the first and in the second step.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoubleStrikeHitsTheUnblockedPlayerTwice(bool grant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var dancer = await Subject(game, "Fallaji Chaindancer", "Double strike", grant); // 2/4
        var fought = await Fight(game, game.Alice, [dancer]);
        fought.Damage.Where(hit => ReferenceEquals(hit.Source, dancer)).Select(hit => (hit.IsFirstStrike, hit.Amount))
            .Should().Equal(grant ? [(true, 2), (false, 2)] : [(false, 2)]);
        game.Bob.LifeTotal.Should().Be(grant ? 16 : 18);
    }

    /// <summary>CR 702.20b: attacking doesn't cause a creature with vigilance to tap.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VigilanceKeepsTheAttackerUntapped(bool grant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var mastodon = await Subject(game, "Bastion Mastodon", "Vigilance", grant);
        var fought = await Fight(game, game.Alice, [mastodon]);
        fought.Attacked(mastodon).Should().BeTrue();
        mastodon.IsTapped.Should().Be(!grant);
        game.Bob.LifeTotal.Should().Be(16);
    }

    /// <summary>CR 702.19b: a creature with trample assigns what is beyond lethal damage to the blocker to the player.</summary>
    [Theory]
    [InlineData("Henge Guardian", 3, 4)]
    [InlineData("Insatiable Souleater", 5, 1)]
    public async Task TrampleAssignsTheRestToThePlayer(string name, int power, int toughness)
    {
        foreach (var grant in new[] { false, true })
        {
            using var game = CombatKeywordLinesInAGameTests.NewGame();
            var trampler = await Subject(game, name, "Trample", grant);
            (trampler.GetEffectivePower(), trampler.GetEffectiveToughness()).Should().Be((power, toughness));
            var memnite = Put(game, game.Bob, "Memnite"); // 1/1
            var fought = await Fight(game, game.Alice, [trampler], (memnite, trampler));
            fought.DealtBy(trampler, memnite).Should().Be(grant ? 1 : power);
            fought.DealtBy(trampler, game.Bob).Should().Be(grant ? power - 1 : 0);
        }
    }

    /// <summary>CR 702.15b: damage dealt by a source with lifelink causes its controller to gain that much life, once.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LifelinkGainsTheDamageThatWasDealt(bool grant, bool blocked)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var bug = await Subject(game, "Prakhata Pillar-Bug", "Lifelink", grant); // 2/3
        var spider = Put(game, game.Bob, "Giant Spider");
        var fought = await Fight(game, game.Alice, [bug], blocked ? [(spider, bug)] : Array.Empty<(Permanent, Permanent)>());
        fought.DealtBy(bug, blocked ? spider : game.Bob).Should().Be(2);
        game.Alice.LifeTotal.Should().Be(grant ? 22 : 20);
    }

    /// <summary>CR 702.15b, 702.7b, 613.1f: two grants of the same keyword make the creature have it, not have it twice. The damage is
    /// dealt once and lifelink gains it once.</summary>
    [Theory]
    [InlineData("Prakhata Pillar-Bug", "Lifelink")]
    [InlineData("Kessig Wolf", "First strike")]
    public async Task TwoGrantsOfTheSameKeywordDoNotDoubleItsEffect(string name, string keyword)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var source = Table.Of(game).Put(name);
        for (var i = 0; i < 2; i++) await Activate(game, game.Alice, source, Reading(name, keyword));
        await game.ResolveAsync();
        game.Services.Effects.RegisteredEffects.Should().HaveCount(2);
        CombatAbilities.HasKeyword(source, keyword).Should().BeTrue();
        var blocker = Put(game, game.Bob, "Giant Spider"); // 2/4
        var fought = await Fight(game, game.Alice, [source], (blocker, source));
        var dealt = fought.Damage.Where(hit => ReferenceEquals(hit.Source, source)).ToList();
        dealt.Should().ContainSingle();
        dealt[0].Amount.Should().Be(source.GetEffectivePower());
        game.Alice.LifeTotal.Should().Be(keyword == "Lifelink" ? 20 + source.GetEffectivePower() : 20);
    }

    /// <summary>CR 702.10b, 302.6: a creature with haste can attack the turn it came under its controller's control, here after
    /// the activation resolved in the main phase.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault]
    public async Task HasteLetsACreatureThatJustArrivedAttack(bool grant)
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        const string name = "Blighted Bat"; // {2}{B}, 2/1 flying; {1}: haste
        var bat = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var land in new[] { "Swamp", "Swamp", "Swamp", "Swamp" }) game.Place(game.Alice, land);
        var activated = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(bat, []));
        for (var i = 0; i < 8; i++)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                if (game.Services.Stack.Count > 0 || bat.Zone != ZoneType.Battlefield || activated || !grant) return PriorityAction.Pass;
                activated = true;
                return new PriorityAction.ActivateAbility(Ability(bat, Reading(name, "Haste")), []);
            });
        var fought = await Fight(game, game.Alice, [bat]);
        fought.Attacked(bat).Should().Be(grant);
        game.Bob.LifeTotal.Should().Be(grant ? 18 : 20);
        CombatAbilities.HasHaste(bat).Should().BeFalse("the grant ended in cleanup (CR 514.2)");
    }

    /// <summary>CR 510.4: first strike given after the first combat damage step began is not first strike for that step. The creature
    /// that had neither first strike nor double strike as it began deals its damage in the second step, together with the blocker.</summary>
    [Fact]
    public async Task FirstStrikeGivenBetweenTheDamageStepsStillDealsItsDamageInTheSecond()
    {
        const string wolfName = "Kessig Wolf"; // 3/1, {1}{R}: first strike
        var table = LiveTable.Create(
            new Seat(Battlefield: [wolfName, "Fencing Ace", "Mountain", "Mountain"]), new Seat(Battlefield: ["Hill Giant"]));
        using var facade = table.Facade;
        var wolf = (Permanent)table.In(table.Alice, ZoneType.Battlefield, wolfName);
        var ace = table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        var giant = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.Attack.AddRange([wolf.InstanceId, ace.InstanceId]);
        table.Blocks.Add((giant.InstanceId, wolf.InstanceId));
        var hits = new List<(bool Early, int Amount)>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (ReferenceEquals(hit.Source, wolf)) hits.Add((hit.IsFirstStrike, hit.Amount));
        });

        await table.RunAsync(table.InStep(StepStateType.CombatDamage,
            () => new ActivateAbilityCommand(wolf.InstanceId, Ability(wolf, Reading(wolfName, "First strike")).Id)));

        table.Problems.Should().BeEmpty();
        hits.Should().Equal([(false, 3)], "the wolf dealt its damage in the second step, not in the first (CR 510.4)");
        giant.Zone.Should().Be(ZoneType.Graveyard);
        wolf.Zone.Should().Be(ZoneType.Graveyard, "the giant dealt its damage in the same step");
        CombatAbilities.HasFirstStrike(wolf).Should().BeFalse();
    }
}
