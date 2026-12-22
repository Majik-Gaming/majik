using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The typed two-target fight (CR 701.14), from a loyalty line on a fixture planeswalker (CR 606) and from the spell
/// line of Pounce and Prey Upon: "Target creature you control fights target creature you don't control" or "an opponent
/// controls".
/// </summary>
[Trait("Category", "Guard")]
public sealed class TargetedFightInAGameTests
{
    private const string Fights = "−2: Target creature you control fights target creature you don't control.";
    private const string Opposed = "−2: Target creature you control fights target creature an opponent controls.";
    private const string Walker = "Fight Walker";

    private static LoyaltyAbilityDef Read(string line)
    {
        var host = new CardEntity { Name = Walker, TypeLine = "Legendary Planeswalker — Walker", Layout = "normal", OracleText = line };
        var frame = Grammar.Engine.ReadLine<LoyaltyAbilityDef>(line, host, out _);
        frame.Should().NotBeNull($"\"{line}\" is a loyalty line");
        Grammar.Engine.Start().Render(NodeKind.Ability, frame!).Should().Be(line);
        return frame!;
    }

    private static Permanent PutWalker(TestGame game, Player player, string line, int loyalty = 5)
    {
        var builder = CardDefinition.Planeswalker(Walker, "{0}", loyalty).WithAbility(Read(line));
        return (Permanent)game.Enter(player, DefinitionBuild.Build(builder.Build(), player));
    }

    private static Task<bool> Activate(TestGame game, Player player, Permanent walker) =>
        game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(), []));

    private static async Task<bool> Fight(TestGame game, Player player, Permanent walker, Permanent mine, Permanent theirs)
    {
        game.Script(player).QueueTargets([mine]);
        game.Script(player).QueueTargets([theirs]);
        return await Activate(game, player, walker);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    // ---- The spell lines.

    [Theory]
    [InlineData("Pounce", "1G")]
    [InlineData("Go for Blood", "1R")]
    public async Task ASpellDealsBothPowersTogether_AndNeitherIsCombatDamage(string name, string mana)
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        var hits = game.Record<DamageDealtEvent>();

        await ScenarioKit.Cast(game, game.Alice, name, mana, mine, theirs);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.MarkedDamage.Should().Be(2);
        hits.Should().HaveCount(2).And.OnlyContain(h => h.DamageType != DamageType.Combat);
    }

    [Fact]
    public async Task TheSpellsTargetsAreOneOfYoursAndOneOfAnOpponentsAtFourSeats()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var mine = Put(game, game.Alice, "Craw Wurm");
        var opponents = game.Players.Skip(1).Select(p => Put(game, p, "Grizzly Bears")).ToArray();
        var other = Put(game, game.Alice, "Grizzly Bears");

        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, opponents[2]);

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => first.LegalCandidates.Should().BeEquivalentTo(new[] { mine, other }),
            second => second.LegalCandidates.Should().BeEquivalentTo(opponents));
    }

    [Theory]
    [InlineData("leaves", true)]
    [InlineData("leaves", false)]
    [InlineData("stops being a creature", true)]
    [InlineData("stops being a creature", false)]
    [InlineData("changes control", true)]
    [InlineData("changes control", false)]
    [InlineData("leaves and returns", true)]
    [InlineData("leaves and returns", false)]
    public async Task NoDamageEitherWayWhenEitherTargetIsIllegal(string how, bool own)
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, own && how == "stops being a creature" ? "Forest" : "Craw Wurm");
        var theirs = Put(game, game.Bob, !own && how == "stops being a creature" ? "Forest" : "Craw Wurm");
        var changed = own ? mine : theirs;
        var animation = TypeEffects.AddType(changed, CardType.Creature);
        if (changed.Name == "Forest")
        {
            game.Services.Effects.Register(animation);
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(changed, 3, 7));
        }
        var hits = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, theirs);

        switch (how)
        {
            case "leaves":
                ScenarioKit.Leave(game, changed, ZoneType.Exile);
                break;
            case "leaves and returns":
                ScenarioKit.Leave(game, changed, ZoneType.Exile);
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(changed, ZoneType.Exile, ZoneType.Battlefield, own ? game.Alice : game.Bob);
                break;
            case "stops being a creature":
                game.Services.Effects.Unregister(animation);
                break;
            default:
                game.Services.Effects.Register(ControlEffects.Gain(changed, own ? game.Bob : game.Alice));
                break;
        }

        await game.ResolveAsync();

        hits.Should().BeEmpty("CR 701.14b, 608.2b");
        mine.MarkedDamage.Should().Be(0);
        theirs.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task DeathtouchAndLifelinkOfEachCreatureApply()
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.Grant(mine, "Deathtouch"));
        game.Services.Effects.Register(AbilityEffects.Grant(theirs, "Lifelink"));

        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, theirs);
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard, "one damage from a deathtouch source is lethal");
        game.Bob.LifeTotal.Should().Be(26, "lifelink gains what it dealt");
    }

    [Fact]
    public async Task WitherDamageIsMinusOneCounters()
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.Grant(mine, "Wither"));

        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, theirs);
        await game.ResolveAsync();

        theirs.Counters.Count(Counters.CounterType.MinusOneMinusOne).Should().Be(2);
    }

    [Fact]
    public async Task PreventionOnOneSideLeavesTheOtherSidesDamage()
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Craw Wurm");
        using (game.Game.EnterScope())
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(mine, 20));

        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, theirs);
        await game.ResolveAsync();

        mine.MarkedDamage.Should().Be(0);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Graveyard, "the other side's damage is dealt (CR 615)");
    }

    // ---- The loyalty lines.

    // The whole-line family claims the line, defines the frame the games below play, and writes its source.
    [Theory]
    [InlineData(Fights, "TargetSpec.CreaturePermanentYouDontControl")]
    [InlineData(Opposed, "ObjectFilter.AnOpponentControls")]
    public void TheLoyaltyLineFamilyClaimsAndWritesTheFight(string line, string theirs)
    {
        var family = new LoyaltyLineFamily();
        var card = new CardEntity { Name = Walker, TypeLine = "Legendary Planeswalker — Walker", Layout = "normal", OracleText = line };
        var reading = family.Read(card, PrintedLines.Of(card).Single(printed => printed.Text == line));

        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(line);
        var ability = family.Define(reading!)!.Value.Single();
        ability.Should().Be(Read(line));
        ((IAbilitySourceWriter)family).TryWriteAbility(ability, Walker)!.Value.Call.Should()
            .Contain("ObjectFilter.YouControl").And.Contain(theirs).And.Contain("new EffectDef.Fight(0, 1)");
    }

    [Theory]
    [InlineData(Fights)]
    [InlineData(Opposed)]
    public async Task ALoyaltyAbilityFightsBothSidesOnResolution(string line)
    {
        using var game = new TestGame();
        var walker = PutWalker(game, game.Alice, line);
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);

        (await Fight(game, game.Alice, walker, mine, theirs)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(3, "the counters are the cost (CR 606.4)");
        theirs.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.MarkedDamage.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutACreatureOnBothSidesTheAbilityIsNotActivated(bool onlyMine)
    {
        using var game = new TestGame();
        var walker = PutWalker(game, game.Alice, Fights);
        if (onlyMine) Put(game, game.Alice, "Craw Wurm");
        else Put(game, game.Bob, "Craw Wurm");
        game.SetTurn(game.Alice);

        (await Activate(game, game.Alice, walker)).Should().BeFalse("CR 602.2b, 601.2c");
        walker.GetEffectiveLoyalty().Should().Be(5);
    }

    [Fact]
    public async Task TheWalkerDyingFromItsCostStillResolvesTheFight()
    {
        using var game = new TestGame();
        var walker = PutWalker(game, game.Alice, Fights, loyalty: 2);
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);

        (await Fight(game, game.Alice, walker, mine, theirs)).Should().BeTrue();
        await game.ResolveAsync();

        walker.Zone.Should().Be(ZoneType.Graveyard, "CR 704.5i");
        theirs.Zone.Should().Be(ZoneType.Graveyard, "CR 113.7a");
    }

    [Fact]
    public async Task AFightersControllerConceding_LeavesNoFightAndTheGameGoesOn()
    {
        using var game = new TestGame(carol: new());
        var walker = PutWalker(game, game.Alice, Fights);
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Craw Wurm");
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Alice);
        (await Fight(game, game.Alice, walker, mine, theirs)).Should().BeTrue();

        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        hits.Should().BeEmpty("CR 800.4a, 701.14b");
        mine.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task TheAbilityOffersYourCreaturesThenThoseOfEveryOpponentAtFourSeats()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var walker = PutWalker(game, game.Alice, Opposed);
        var mine = Put(game, game.Alice, "Craw Wurm");
        var opponents = game.Players.Skip(1).Select(p => Put(game, p, "Grizzly Bears")).ToArray();
        game.SetTurn(game.Alice);

        (await Fight(game, game.Alice, walker, mine, opponents[2])).Should().BeTrue();

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => first.LegalCandidates.Should().BeEquivalentTo(new[] { mine }),
            second => second.LegalCandidates.Should().BeEquivalentTo(opponents));
    }

    [Theory]
    [InlineData(Fights, "changes control", true)]
    [InlineData(Fights, "changes control", false)]
    [InlineData(Fights, "leaves and returns", true)]
    [InlineData(Fights, "leaves and returns", false)]
    [InlineData(Opposed, "changes control", false)]
    [InlineData(Opposed, "leaves", true)]
    public async Task ALoyaltyFightDealsNoDamageWhenEitherTargetIsIllegal(string line, string how, bool own)
    {
        using var game = new TestGame(carol: new());
        var walker = PutWalker(game, game.Alice, line);
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Craw Wurm");
        var changed = own ? mine : theirs;
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Alice);
        (await Fight(game, game.Alice, walker, mine, theirs)).Should().BeTrue();

        if (how == "changes control")
            game.Services.Effects.Register(ControlEffects.Gain(changed, own ? game.Carol : game.Alice));
        else
        {
            ScenarioKit.Leave(game, changed, ZoneType.Exile);
            if (how == "leaves and returns")
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(changed, ZoneType.Exile, ZoneType.Battlefield, own ? game.Alice : game.Bob);
        }
        await game.ResolveAsync();

        hits.Should().BeEmpty("CR 608.2b, 701.14b");
    }

    // CR 608.2b, 109.5: at three seats another opponent's creature is still one you don't control.
    [Fact]
    public async Task TheFightStillHappensWhenAnotherOpponentTakesTheirCreature()
    {
        using var game = new TestGame(carol: new());
        var mine = Put(game, game.Alice, "Craw Wurm");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Pounce", "1G", mine, theirs);

        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Carol));
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.MarkedDamage.Should().Be(2);
    }

    // CR 702.11b, 702.18a: hexproof stops an opponent's spell only, shroud stops every one.
    [Fact]
    public async Task HexproofAndShroudLimitTheTargets()
    {
        using var game = new TestGame();
        var hexproofOfMine = Put(game, game.Alice, "Craw Wurm");
        var shroudOfMine = Put(game, game.Alice, "Craw Wurm");
        var hexproofOfTheirs = Put(game, game.Bob, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(hexproofOfMine, "Hexproof"));
        game.Services.Effects.Register(AbilityEffects.Grant(shroudOfMine, "Shroud"));
        game.Services.Effects.Register(AbilityEffects.Grant(hexproofOfTheirs, "Hexproof"));

        await ScenarioKit.Cast(game, game.Alice, "Go for Blood", "1R", hexproofOfMine, theirs);

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => first.LegalCandidates.Should().BeEquivalentTo(new[] { hexproofOfMine }),
            second => second.LegalCandidates.Should().BeEquivalentTo(new[] { theirs }));
    }
}
