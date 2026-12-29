using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CombatKeywordCells(ITestOutputHelper output)
{
    private const string FamilyId = "line.combat-keyword";

    public static TheoryData<string> Keywords()
    {
        var data = new TheoryData<string>();
        foreach (var keyword in CombatKeywordFamily.Keywords) data.Add(keyword);
        return data;
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Keywords))]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "flying")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "reach")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "vigilance")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "haste")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "lifelink")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "trample")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "first strike")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "double strike")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "menace")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "defender")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "indestructible")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "hexproof")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "battle cry")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "shadow")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "horsemanship")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "skulk")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "flanking")]
    public Task ControlChange(string keyword) => Sweep(keyword, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Keywords))]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "flying")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "reach")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "vigilance")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "haste")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "lifelink")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "trample")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "first strike")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "double strike")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "menace")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "defender")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "indestructible")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "hexproof")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "battle cry")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "shadow")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "horsemanship")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "skulk")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "flanking")]
    public Task ThreeSeats(string keyword) =>
        Sweep(keyword, Variant.ThreeSeats, () => DefenderConcedesAfterBlocking(keyword));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Keywords))]
    [ExpectsContainedFault]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "flying")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "reach")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "vigilance")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "haste")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "lifelink")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "trample")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "first strike")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "double strike")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "menace")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "defender")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "indestructible")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "hexproof")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "battle cry")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "shadow")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "horsemanship")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "skulk")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "flanking")]
    public Task Copy(string keyword) => Sweep(keyword, Variant.Copy);

    [Fact]
    public void AuditReportsNoMissingCell()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();

        family.Info.Form.Should().Be(ProofForm.Scenarios);
        FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
    }

    // CR 800.4a, 800.4e, 506.4, 510.1b, 510.1c: a departing defender and its blockers do not redirect damage.
    private static async Task DefenderConcedesAfterBlocking(string keyword)
    {
        using var game = NewGame(Variant.ThreeSeats);
        var subject = KeywordSubject(keyword, Variant.ThreeSeats);
        var attacker = subject.Put(game);
        var blockers = Enumerable.Range(0, keyword == "menace" ? 2 : 1).Select(_ =>
            keyword is "shadow" or "horsemanship"
                ? EvasiveBlocker(game, keyword)
                : Other(game, game.Alice, "Storm Crow")).ToArray();
        var companion = Other(game, game.Carol, "Grizzly Bears");
        game.Place(game.Carol, "Forest", ZoneType.Hand);
        game.Place(game.Carol, "Island", ZoneType.Graveyard);

        var beforeCombat = Snapshot.Of(game);
        Snapshot? beforeConcession = null;
        Task? conceded = null;
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            // This snapshot is after the draw and attack declarations, before the concession.
            beforeConcession = Snapshot.Of(game);
            ScenarioKit.Unchanged(beforeCombat, beforeConcession, 0, 1);
            conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
            return PriorityAction.Pass;
        });

        var fought = await Fight(game, game.Carol, [attacker], blockers.Select(b => (b, attacker)).ToArray());

        fought.Refused.Should().BeEmpty();
        fought.Attacks.Should().ContainSingle().Which.DefendingPlayer.Should().BeSameAs(game.Alice);
        foreach (var blocker in blockers)
        {
            fought.Blocked(blocker, attacker).Should().BeTrue();
            blocker.Zone.Should().NotBe(ZoneType.Battlefield, "the defending player owned the blocker (CR 800.4a)");
        }
        conceded.Should().NotBeNull();
        conceded!.IsCompletedSuccessfully.Should().BeTrue("the turn processed the concession before combat damage");
        fought.Damage.Should().BeEmpty("damage cannot be reassigned to another seat (CR 800.4e, 510.1b–c)");
        ScenarioKit.Unchanged(beforeConcession!, Snapshot.Of(game), 1, 2);
        companion.IsTapped.Should().BeFalse();
        companion.WasDealtDamageThisTurn.Should().BeFalse();
    }

    private static Permanent EvasiveBlocker(TestGame game, string keyword) =>
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Evasive blocker", "{0}", 1, 3).WithKeyword(keyword), game.Alice));

    [Theory]
    [InlineData("shadow")]
    [InlineData("horsemanship")]
    [InlineData("skulk")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "shadow")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "horsemanship")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "skulk")]
    public async Task RemovingEvasionAfterTheDeclarationKeepsTheBlock(string keyword)
    {
        using var game = NewGame();
        var attacker = KeywordSubject(keyword).Put(game);
        var blocker = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Matching blocker", "{0}", 2, 3).WithKeyword(keyword), game.Bob));
        AtPriority(game, StepStateType.DeclareBlockers, () =>
        {
            game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(attacker, keyword));
            CombatAbilities.HasKeyword(attacker, keyword).Should().BeFalse();
        });

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocked(blocker, attacker).Should().BeTrue();
        fought.DealtBy(attacker, blocker).Should().Be(2);
        fought.DealtBy(attacker, game.Bob).Should().Be(0);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "flanking")]
    public async Task FlankingDoesNotAffectABlockerThatLeftAndReturned()
    {
        using var game = NewGame();
        var attacker = KeywordSubject("flanking").Put(game);
        var blocker = Other(game, game.Bob, "Grizzly Bears");
        var old = blocker.Ref;
        var cloudshift = game.Place(game.Bob, "Cloudshift", ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([blocker]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Bob, "W");
            return new PriorityAction.CastSpell(cloudshift, [blocker]);
        });
        var returnedPower = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Flanking" })
                returnedPower = blocker.GetEffectivePower();
        });

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        blocker.Ref.Should().NotBe(old);
        returnedPower.Should().Be(2);
        fought.Damage.Should().BeEmpty();
    }

    [Theory]
    [InlineData("flying")]
    [InlineData("reach")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "flying")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "reach")]
    public async Task LosingFlyingOrReachAfterBlocksKeepsTheBlock(string keyword)
    {
        using var game = NewGame();
        var attacker = Other(game, game.Alice, "Storm Crow");
        var blocker = Other(game, game.Bob, keyword == "flying" ? "Storm Crow" : "Giant Spider");
        AtPriority(game, StepStateType.DeclareBlockers, () =>
        {
            CombatAbilities.HasKeyword(blocker, keyword).Should().BeTrue();
            game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(blocker, keyword));
            CombatAbilities.HasKeyword(blocker, keyword).Should().BeFalse();
        });

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocked(blocker, attacker).Should().BeTrue("the block was legal when declared (CR 509.1b, 702.9b, 702.17b)");
        fought.DealtBy(attacker, blocker).Should().Be(1, "the block still stands (CR 506.4a, 509.1h)");
        fought.DealtBy(attacker, game.Bob).Should().Be(0);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "menace")]
    public async Task MenaceStaysBlockedWhenOneBlockerLeaves()
    {
        using var game = NewGame();
        var attacker = KeywordSubject("menace").Put(game);
        var leaves = Other(game, game.Bob, "Grizzly Bears");
        var stays = Other(game, game.Bob, "Hill Giant");
        AtPriority(game, StepStateType.DeclareBlockers, () => ScenarioKit.Leave(game, leaves));

        var fought = await Fight(game, game.Alice, [attacker], (leaves, attacker), (stays, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocked(leaves, attacker).Should().BeTrue("menace required both declarations (CR 702.111b)");
        fought.Blocked(stays, attacker).Should().BeTrue();
        leaves.Zone.Should().Be(ZoneType.Graveyard);
        fought.DealtBy(attacker, stays).Should().Be(2, "the remaining creature still blocks (CR 509.1g–h)");
        fought.DealtBy(attacker, leaves).Should().Be(0);
        fought.DealtBy(attacker, game.Bob).Should().Be(0);
    }

    [Theory]
    [InlineData("vigilance")]
    [InlineData("haste")]
    [InlineData("defender")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "vigilance")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "haste")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "defender")]
    public async Task KeywordChangeAfterAttacksKeepsTheDeclaration(string keyword)
    {
        using var game = NewGame();
        var subject = KeywordSubject(keyword == "defender" ? null : keyword);
        var attacker = keyword == "haste" ? subject.Build(game, ZoneType.Hand) : subject.Put(game);
        if (keyword == "haste")
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(attacker, []));

        AtPriority(game, StepStateType.DeclareAttackers, () =>
        {
            if (keyword == "haste")
                attacker.HasSummoningSickness.Should().BeTrue("haste let it attack the turn it entered (CR 702.10b)");
            var effect = keyword == "defender"
                ? AbilityEffects.GrantUntilEndOfTurn(attacker, keyword)
                : AbilityEffects.RemoveUntilEndOfTurn(attacker, keyword);
            game.Services.Effects.Register(effect);
            CombatAbilities.HasKeyword(attacker, keyword).Should().Be(keyword == "defender");
            attacker.IsTapped.Should().Be(keyword != "vigilance", "tapping was decided when it attacked (CR 508.1f, 702.20b)");
        });

        var fought = await Fight(game, game.Alice, [attacker]);

        fought.Refused.Should().BeEmpty();
        fought.Attacked(attacker).Should().BeTrue();
        fought.DealtBy(attacker, game.Bob).Should().Be(2, "the declaration stands (CR 506.4a, 702.3b, 702.10b)");
        attacker.IsTapped.Should().Be(keyword != "vigilance");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "trample")]
    public async Task TrampleDealsAllItsDamageToThePlayerWhenTheBlockerLeaves()
    {
        using var game = NewGame();
        var attacker = KeywordSubject("trample").Put(game);
        var blocker = Other(game, game.Bob, "Hill Giant");
        AtPriority(game, StepStateType.DeclareBlockers, () => ScenarioKit.Leave(game, blocker));

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocked(blocker, attacker).Should().BeTrue();
        blocker.Zone.Should().Be(ZoneType.Graveyard);
        fought.DealtBy(attacker, blocker).Should().Be(0);
        fought.DealtBy(attacker, game.Bob).Should().Be(2, "no blockers remain at damage assignment (CR 702.19d)");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "lifelink")]
    public async Task ASourceThatLeftStillHasDeathtouchAndLifelink()
    {
        using var game = NewGame();
        var nighthawk = Subject(game, "Vampire Nighthawk");
        var giant = Other(game, game.Bob, "Hill Giant");
        var ping = new ActivatedAbility(nighthawk, game.Alice,
            effects: [Fx.Inline("This creature deals 1 damage to Hill Giant", () => Fx.DealDamageAny(giant, 1, nighthawk))]);
        nighthawk.AddAbility(ping);
        (await game.ActivateAsync(game.Alice, ping)).Should().BeTrue();

        ScenarioKit.Leave(game, nighthawk);
        await game.ResolveAsync();

        nighthawk.Zone.Should().Be(ZoneType.Graveyard);
        giant.Zone.Should().Be(ZoneType.Graveyard, "it last had deathtouch (CR 113.7a, 702.2e)");
        game.Alice.LifeTotal.Should().Be(21, "it last had lifelink (CR 702.15c)");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "lifelink")]
    public async Task LifelinksLifeGainCanBeReplaced()
    {
        using var game = NewGame();
        var nighthawk = Subject(game, "Vampire Nighthawk");
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);

        var fought = await Fight(game, game.Alice, [nighthawk]);

        fought.DealtBy(nighthawk, game.Bob).Should().Be(2);
        game.Alice.LifeTotal.Should().Be(24, "Boon Reflection doubles the 2 life lifelink gains (CR 614.1a, 702.15b)");
    }

    [Theory]
    [InlineData("deathtouch", "Hill Giant", 2, 0, 3, 0, false)]
    // One point gets through the shield, and deathtouch acts on the damage that is left (CR 702.2b, 615.1).
    [InlineData("deathtouch", "Hill Giant", 1, 1, 3, 0, true)]
    [InlineData("trample", "Memnite", 1, 0, 1, 1, false)]
    [InlineData("first strike", "Grizzly Bears", 2, 0, 2, 0, false)]
    [InlineData("double strike", "Grizzly Bears", 2, 2, 2, 0, true)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "trample")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "first strike")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "double strike")]
    public async Task PreventionChangesDamageAfterItIsAssigned(
        string keyword, string blockerName, int prevention, int dealt, int counterDamage, int excess, bool blockerDies)
    {
        using var game = NewGame();
        var attacker = KeywordSubject(keyword).Put(game);
        var blocker = Other(game, game.Bob, blockerName);
        var shield = new PreventNextNDamageToCreatureShield(blocker, prevention);
        AtPriority(game, StepStateType.DeclareBlockers, () => game.Services.Replacements.Register(shield));
        // The priority between the two damage steps: a strike's shield is used, and the blocker has not hit back.
        var strikes = keyword is "first strike" or "double strike";
        (int Shield, ZoneType Attacker)? betweenSteps = null;
        if (strikes)
            AtPriority(game, StepStateType.CombatDamage,
                () => betweenSteps = (shield.RemainingPool, attacker.Zone));

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocked(blocker, attacker).Should().BeTrue();
        shield.RemainingPool.Should().Be(0, "the blocker's assigned damage used the shield (CR 615.1)");
        var returnHit = fought.Damage.Should().ContainSingle(d =>
            ReferenceEquals(d.Source, blocker) && ReferenceEquals(d.TargetCard, attacker)).Which;
        returnHit.Amount.Should().Be(counterDamage);
        returnHit.IsFirstStrike.Should().BeFalse("the blocker deals its damage in the regular step (CR 510.4)");
        if (strikes)
            betweenSteps.Should().Be((0, ZoneType.Battlefield), "the shield met the first damage step (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker) && ReferenceEquals(d.TargetCard, blocker))
            .Select(d => (d.IsFirstStrike, d.Amount)).Should().Equal(
                dealt > 0 ? [(false, dealt)] : Array.Empty<(bool, int)>(),
                "prevented damage is not dealt, and only double strike hits again (CR 615.6, 702.4b)");
        blocker.Zone.Should().Be(blockerDies ? ZoneType.Graveyard : ZoneType.Battlefield, "prevented damage cannot destroy it (CR 702.2b, 615.6)");
        fought.DealtBy(attacker, game.Bob).Should().Be(excess, "trample assigns lethal first, even when damage will be prevented (CR 702.19b)");
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "first strike")]
    public async Task FirstStrikeLostAfterDealingDamageDealsNoMoreInTheRegularStep(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "first strike");
        var blocker = Other(game, table.Foe, "Hill Giant");
        var ran = BetweenTheDamageSteps(game, attacker, () =>
        {
            game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(attacker, "first strike"));
            CombatAbilities.HasKeyword(attacker, "first strike").Should().BeFalse();
        });

        var fought = await Fight(game, table.You, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(true, 2)], "it dealt its damage in the first step and is not one of the creatures that deal it in the second (CR 702.7c, 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, blocker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(false, 3)], "the blocker had neither keyword when the first step began (CR 510.4)");
        attacker.Zone.Should().Be(ZoneType.Graveyard, "the blocker dealt lethal damage");
        blocker.Zone.Should().Be(ZoneType.Battlefield, "it took 2 damage only");
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "first strike")]
    public async Task FirstStrikeGainedAfterTheFirstStepStillLetsTheCreatureDealItsRegularDamage(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "first strike");
        var blocker = Other(game, table.Foe, "Hill Giant");
        var ran = BetweenTheDamageSteps(game, attacker, () =>
        {
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(blocker, "first strike"));
            CombatAbilities.HasKeyword(blocker, "first strike").Should().BeTrue();
        });

        var fought = await Fight(game, table.You, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, blocker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(false, 3)], "gaining first strike after the first step does not preclude damage in the second (CR 702.7c)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => d.IsFirstStrike)
            .Should().Equal([true], "the first striker does not deal damage again (CR 510.4)");
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "first strike")]
    public async Task FirstStrikeThatGainsDoubleStrikeBetweenTheStepsDealsDamageAgain(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "first strike");
        var ran = BetweenTheDamageSteps(game, attacker, () =>
        {
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(attacker, "double strike"));
            CombatAbilities.HasKeyword(attacker, "double strike").Should().BeTrue();
        });

        var fought = await Fight(game, table.You, [attacker]);

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(true, 2), (false, 2)], "a first striker given double strike after the first step deals damage in the second (CR 702.4d)");
        table.Foe.LifeTotal.Should().Be(16);
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "first strike")]
    public async Task FirstStrikeThatLeavesBetweenTheStepsIsNotHitBack(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "first strike");
        var blocker = Other(game, table.Foe, "Hill Giant");
        var ran = BetweenTheDamageSteps(game, attacker, () => ScenarioKit.Leave(game, attacker));

        var fought = await Fight(game, table.You, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(true, 2)], "it dealt its first-step damage and no more (CR 702.7b)");
        fought.Damage.Should().NotContain(d => ReferenceEquals(d.Source, blocker),
            "the blocker has no remaining attacker to assign damage to (CR 400.7, 506.4, 510.1d)");
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "double strike")]
    public async Task DoubleStrikeLostAfterTheFirstStepDealsNoSecondDamage(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "double strike");
        var ran = BetweenTheDamageSteps(game, attacker, () =>
        {
            game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(attacker, "double strike"));
            CombatAbilities.HasKeyword(attacker, "double strike").Should().BeFalse();
        });

        var fought = await Fight(game, table.You, [attacker]);

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(true, 2)], "losing double strike during the first step stops it dealing damage in the second (CR 702.4c)");
        table.Foe.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [InlineData(Variant.Copy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "double strike")]
    public async Task DoubleStrikeThatLeavesBetweenTheStepsGainsLifeOnlyOnce(Variant variant)
    {
        using var game = NewGame(variant);
        var table = Table.Of(game);
        var attacker = StrikeAttacker(game, "double strike", "lifelink");
        var life = game.Record<LifeChangedEvent>();
        var ran = BetweenTheDamageSteps(game, attacker, () => ScenarioKit.Leave(game, attacker));

        var fought = await Fight(game, table.You, [attacker]);

        fought.Refused.Should().BeEmpty();
        ran().Should().BeTrue("the attacker's controller had priority between the damage steps (CR 510.4)");
        fought.Damage.Where(d => ReferenceEquals(d.Source, attacker)).Select(d => (d.IsFirstStrike, d.Amount))
            .Should().Equal([(true, 2)], "it left before the second step (CR 400.7, 702.4b)");
        life.Where(e => e.Player == table.You).Select(e => e.NewLife - e.PreviousLife)
            .Should().Equal([2], "lifelink gained life for the one hit it dealt (CR 702.15b)");
        table.You.LifeTotal.Should().Be(22);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "indestructible")]
    public async Task LosingIndestructibleWithLethalDamageMarkedDestroysIt()
    {
        using var game = NewGame();
        var attacker = KeywordSubject("indestructible").Put(game);
        var blocker = Other(game, game.Bob, "Hill Giant");
        AtPriority(game, StepStateType.CombatDamage, () =>
        {
            attacker.MarkedDamage.Should().Be(3, "it was dealt lethal damage and is indestructible (CR 704.5g, 702.12b)");
            attacker.Zone.Should().Be(ZoneType.Battlefield);
            game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(attacker, "indestructible"));
        });

        var fought = await Fight(game, game.Alice, [attacker], (blocker, attacker));

        fought.Refused.Should().BeEmpty();
        attacker.Zone.Should().Be(ZoneType.Graveyard, "the lethal damage is still marked (CR 120.6, 704.5g)");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "hexproof")]
    public async Task HexproofGainedAfterTheSpellTargetedItStopsTheSpell()
    {
        using var game = NewGame();
        game.SetTurn(game.Alice);
        var card = KeywordSubject("hexproof").Put(game);
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(card, "hexproof"));
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, card)).Should().BeTrue("it has no hexproof as the target is chosen (CR 115, 702.11b)");

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(card, "hexproof"));
        await game.ResolveAsync();

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.MarkedDamage.Should().Be(0, "its only target is illegal on resolution (CR 608.2b, 702.11b)");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "battle cry")]
    public async Task ABattleCrySourceThatLeftStillPumpsTheOtherAttackers()
    {
        using var game = NewGame();
        var source = KeywordSubject("battle cry").Put(game);
        var bears = Other(game, game.Alice, "Grizzly Bears");
        AtPriority(game, StepStateType.DeclareAttackers, () => ScenarioKit.Leave(game, source));

        var fought = await Fight(game, game.Alice, [source, bears]);

        fought.Refused.Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Graveyard, "it left with its trigger on the stack");
        fought.DealtBy(bears, game.Bob).Should().Be(3, "the trigger resolves without its source (CR 113.7a, 702.91a)");
    }

    private static Permanent StrikeAttacker(TestGame game, params string[] keywords)
    {
        var table = Table.Of(game);
        var builder = CardDefinition.Creature("Combat Keyword Creature", "{0}", 2, 2);
        foreach (var keyword in keywords)
            builder.WithKeyword(KeywordNames.All.Single(k => k.Equals(keyword, StringComparison.OrdinalIgnoreCase)));

        var staged = game.Place(table.Owner, (Permanent)DefinitionBuild.Build(builder, table.Owner));
        var attacker = table.TakeNow(staged);
        attacker.ClearSummoningSickness();
        return attacker;
    }

    private static CombatSubject KeywordSubject(string? keyword, Variant variant = Variant.Plain)
    {
        const string name = "Combat Keyword Creature";
        var builder = CardDefinition.Creature(name, "{0}", 2, 2);
        if (keyword is not null)
            builder.WithKeyword(KeywordNames.All.Single(k => k.Equals(keyword, StringComparison.OrdinalIgnoreCase)));
        return new CombatSubject(name, variant, k => k == keyword, true, builder.Build());
    }

    private static void AtPriority(TestGame game, StepStateType step, Action act) =>
        game.Script(game.Alice).QueuePriorityAt(step, _ =>
        {
            act();
            return PriorityAction.Pass;
        });

    /// <summary>The attacker's controller acts at the priority between the two combat damage steps (CR 510.4).
    /// The returned function says whether that priority came.</summary>
    private static Func<bool> BetweenTheDamageSteps(TestGame game, Permanent attacker, Action act)
    {
        var damage = game.Record<CombatDamageDealtEvent>();
        var ran = false;
        game.Script(Table.Of(game).You).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var hit = damage.Should().ContainSingle("only the first strike damage has been dealt when priority arrives").Which;
            hit.IsFirstStrike.Should().BeTrue();
            hit.Source.Should().BeSameAs(attacker);
            ran = true;
            act();
            return PriorityAction.Pass;
        });
        return () => ran;
    }

    private async Task Sweep(string keyword, Variant variant, Func<Task>? extra = null)
    {
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), async () =>
        {
            var played = await new CombatKeywordProof().Sweep(keyword, variant, PlaysCard, output);
            if (played && extra is not null) await extra();
        });
        output.WriteLine($"Combat cell: {variant} / {keyword}, " +
            $"{GC.GetTotalAllocatedBytes(precise: true) - allocated} allocated bytes");
    }
}
