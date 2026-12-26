using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

// The three released cards beside a second effect: each game has another card changing what the requirement reads.
public sealed partial class GroupAttackRequirementInAGameTests
{
    private static async Task Attach(TestGame game, Player player, string name, Permanent host)
    {
        var aura = game.Place(player, name, ZoneType.Hand);
        game.SetTurn(player);
        game.AddMana(player, "WWUUBBRRGG");
        Assert.True(await game.CastAsync(player, aura, host));
        await game.ResolveAsync();
        Assert.Same(host, ((Permanent)aura).AttachedTo);
    }

    private static (int, int) Size(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    private static bool Juggernaut(Permanent p) => CurrentCharacteristics.HasSubtype(p, CardSubtype.Juggernaut);

    // CR 613.4b, 613.7. The later of the two effects sets the size and the types.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task GraazAndAnElkAuraApplyInTimestampOrder(int seats, bool graazFirst)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Permanent? graaz = null;
        if (graazFirst) graaz = Put(game, game.Alice, Graaz);
        await Attach(game, game.Bob, "Kenrith's Transformation", bears);
        graaz ??= Put(game, game.Alice, Graaz);

        Assert.Equal(!graazFirst, Juggernaut(bears));
        Assert.True(CurrentCharacteristics.HasSubtype(bears, CardSubtype.Elk));
        Assert.Equal(graazFirst ? (3, 3) : (5, 3), Size(bears));
        Assert.Equal(graazFirst ? [graaz] : new[] { bears, graaz }, Request(game, game.Alice).MustAttack);
        var wall = Put(game, game.Bob, "Wall of Stone");
        Assert.Equal(graazFirst, BlockLegality.CanBlock(wall, bears, out _));

        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(_ => Request(game, game.Alice).Repair(CombatPlan.None));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(graazFirst ? 1 : 2, attacks.Count);
        Assert.Equal(graazFirst ? 13 : 8, game.Players.Skip(1).Min(p => p.LifeTotal));
    }

    // CR 613.6. Graaz without abilities still gives the types and the size it began to give in layer 4, but
    // neither combat rule. It is an Elk, so nothing asks it to attack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazAsAnElkGivesTypesAndSizeButNoCombatRule(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var graaz = Put(game, game.Alice, Graaz);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        await Attach(game, game.Bob, "Kenrith's Transformation", graaz);
        var wall = Put(game, game.Bob, "Wall of Stone");
        Assert.Equal((3, 3), Size(graaz));
        Assert.True(Juggernaut(bears));
        Assert.Equal((5, 3), Size(bears));
        Assert.Empty(Request(game, game.Alice).MustAttack);
        Assert.True(BlockLegality.CanBlock(wall, bears, out _));
        Assert.Null(Request(game, game.Alice).Check(CombatPlan.None));
    }

    // CR 707.2, 109.5. A Clone of Graaz under another player works for that player only, and each of two under one
    // player makes the other a 5/3.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACloneOfGraazRulesItsOwnSideAndTwoOnOneSideRuleEachOther(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Hill Giant");
        game.Script(game.Bob).QueueFromPile(graaz);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        clone.ClearSummoningSickness();
        Assert.Equal((7, 5), Size(clone));
        Assert.Equal((7, 5), Size(graaz));
        Assert.Equal((5, 3), Size(theirs));
        Assert.Equal([graaz, mine], Request(game, game.Alice).MustAttack);
        Assert.Equal(new HashSet<Permanent> { theirs, clone }, Request(game, game.Bob).MustAttack.ToHashSet());
        Assert.Equal(1, Request(game, game.Alice).RequirementsObeyed(mine, game.Bob));

        // Before the legend rule is checked (CR 704.5j) each is the other's "other creature".
        var steal = ControlEffects.Gain(clone, game.Alice);
        game.Services.Effects.Register(steal);
        Assert.Equal((5, 3), Size(clone));
        Assert.Equal((5, 3), Size(graaz));
        Assert.Equal(2, Request(game, game.Alice).RequirementsObeyed(mine, game.Bob));
        Assert.Empty(Request(game, game.Bob).MustAttack);
        Assert.Equal((3, 3), Size(theirs));
    }

    // CR 301.7, 613. A crewed Vehicle is another creature: a 5/3 Juggernaut that must attack; uncrewed it is neither.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazRulesACrewedVehicleOnlyWhileItIsACreature(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var skiff = Put(game, game.Alice, "Sky Skiff");
        var crew = Put(game, game.Alice, "Grizzly Bears");
        Assert.False(Juggernaut(skiff));
        Assert.Equal([graaz, crew], Request(game, game.Alice).MustAttack);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueChoice(_ => [crew]);
        var ability = skiff.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().First();
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.True(crew.IsTapped);
        Assert.True(Juggernaut(skiff));
        Assert.Equal((5, 3), Size(skiff));
        Assert.Equal([graaz, skiff], Request(game, game.Alice).MustAttack);
    }

    // CR 613.4b. Mutavault's later effect sets 2/2, and it has every creature type, so the group still holds it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazRulesAnAnimatedLandAndAChangelingOfAnotherPlayerIsAWall(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var land = Put(game, game.Alice, "Mutavault");
        var changeling = Put(game, game.Bob, "Woodland Changeling");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        var animate = land.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Last();
        Assert.True(await game.ActivateAsync(game.Alice, animate));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.Equal((2, 2), Size(land));
        Assert.Equal(new HashSet<Permanent> { graaz, land }, Request(game, game.Alice).MustAttack.ToHashSet());
        Assert.False(BlockLegality.CanBlock(changeling, land, out _));
        Assert.False(BlockLegality.CanBlock(changeling, graaz, out _));
        Assert.Empty(Request(game, game.Bob).MustAttack);
    }

    // CR 508.1d. A tax on attacking the player leaves the player's planeswalker free: the requirement stands, and
    // attacking the walker obeys it. With every defender taxed nothing is required, and paying is still allowed.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATaxLeavesOnlyTheFreeDefendersRequired(int seats)
    {
        var table = Table(seats, new(Battlefield: ["Serra Angel", "Plains", "Plains"]),
            new(Battlefield: ["Angler Turtle", "Propaganda", "Jace Beleren"]));
        using var game = table.Facade;
        var angel = table.In(table.Alice, ZoneType.Battlefield, "Serra Angel").InstanceId;
        var jace = table.In(table.Bob, ZoneType.Battlefield, "Jace Beleren");
        var seen = false;
        await Play(table, 1, async prompt =>
        {
            if (prompt.AttackOptions is null) return false;
            seen = true;
            Assert.True(Assert.Single(prompt.AttackOptions).MustAttack);
            Assert.Equal(1, prompt.RequirementsToObey);
            Assert.Contains("508.1d", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Submit(table, prompt, new DeclareAttackersCommand([])))).Message);
            await Submit(table, prompt, new DeclareAttackersCommand([new(angel, jace.InstanceId)]));
            return true;
        });
        Assert.True(seen);
        Assert.Equal(20, table.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, jace.Zone);
    }

    [Fact]
    public async Task AtFourSeatsTheRequiredAttackGoesPastTwoTaxesAndTheGoader()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, "Angler Turtle");
        Put(game, game.Carol, "Ghostly Prison");
        for (var i = 0; i < 4; i++) Put(game, game.Alice, "Plains");
        game.Game.Goad(game.Bob, attacker);
        var request = Request(game, game.Alice);
        // Turtle, goad to attack, goad to attack another player (CR 701.15b).
        Assert.Equal(3, request.RequirementsToObey);
        Assert.NotNull(request.Check(new CombatPlan([new(attacker, game.Bob)])));
        Assert.Null(request.Check(new CombatPlan([new(attacker, dave)])));
        Assert.Null(request.Check(new CombatPlan([new(attacker, game.Carol)])));
        Assert.Same(dave, Assert.Single(request.Repair(CombatPlan.None).Attackers).DefendingPlayerOrPlaneswalker);
        Put(game, dave, "Propaganda");
        request = Request(game, game.Alice);
        // Only the goader is free now: the two plain requirements are obeyed there.
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(CombatPlan.None));
        Assert.Null(request.Check(new CombatPlan([new(attacker, game.Bob)])));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BloodshedFeverYieldsToARestrictionAndFollowsTheHostToItsNewController(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var host = Put(game, game.Alice, "Grizzly Bears");
        await Attach(game, game.Bob, "Bloodshed Fever", host);
        Assert.Equal([host], Request(game, game.Alice).MustAttack);
        // The host's own abilities are not the source of the requirement.
        game.Services.Effects.Register(AbilityEffects.LoseAll(host));
        Assert.Equal([host], Request(game, game.Alice).MustAttack);
        // CR 109.5, 611.3a: the aura's controller doesn't matter.
        var steal = ControlEffects.Gain(host, game.Bob);
        game.Services.Effects.Register(steal);
        host.ClearSummoningSickness();
        Assert.Empty(Request(game, game.Alice).MustAttack);
        Assert.Equal([host], Request(game, game.Bob).MustAttack);
        game.Services.Effects.Unregister(steal);
        host.ClearSummoningSickness();
        var attacks = game.Record<CreatureAttacksEvent>();
        await Attach(game, game.Bob, "Pacifism", host);
        Assert.Empty(Request(game, game.Alice).MustAttack);
        Assert.Null(Request(game, game.Alice).Check(CombatPlan.None));
        Assert.NotNull(Request(game, game.Alice).Check(new CombatPlan([new(host, game.Bob)])));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Empty(attacks);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTurtleStopsWhileCreaturesHaveNoAbilitiesOrItIsAnElk(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var fevered = Put(game, game.Alice, "Hill Giant");
        var turtle = Put(game, game.Bob, "Angler Turtle");
        await Attach(game, game.Bob, "Bloodshed Fever", fevered);
        Assert.Equal(3, Request(game, game.Alice).RequirementsToObey);
        var down = Put(game, game.Alice, "Dress Down");
        // The Aura is no creature: its requirement stays (CR 613.1f).
        Assert.Equal([fevered], Request(game, game.Alice).MustAttack);
        game.Leave(down, ZoneType.Exile);
        Assert.Equal(3, Request(game, game.Alice).RequirementsToObey);
        await Attach(game, game.Bob, "Kenrith's Transformation", turtle);
        Assert.Equal([fevered], Request(game, game.Alice).MustAttack);
    }

    // CR 506.1, 508.1d, 500.8. Aurelia untaps the group and adds a combat: each creature is required again there.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AureliaUnderGraazMakesTheGroupAttackInBothCombats(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var aurelia = Put(game, game.Alice, "Aurelia, the Warleader");
        Assert.Equal((5, 3), Size(aurelia));
        for (var i = 0; i < 2; i++)
            game.Script(game.Alice).QueueAttackers(_ =>
            {
                var request = Request(game, game.Alice);
                Assert.Equal([graaz, aurelia], request.MustAttack);
                Assert.NotNull(request.Check(CombatPlan.None));
                return new CombatPlan([new(graaz, game.Bob), new(aurelia, game.Players[^1])]);
            });
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(4, attacks.Count);
    }

    // CR 613.4a-c. The set size replaces one a creature defines for itself, and later changes add to it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazSetsTheBaseSizeUnderOtherChangesAndAWallThatIsNoWallMayBlock(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var graaz = Put(game, game.Alice, Graaz);
        var nightmare = Put(game, game.Alice, "Nightmare");
        var giant = Put(game, game.Alice, "Hill Giant");
        Put(game, game.Alice, "Glorious Anthem");
        var wall = Put(game, game.Bob, "Wall of Stone");
        await Attach(game, game.Bob, "Dead Weight", giant);
        Assert.Equal((6, 4), Size(nightmare));
        Assert.Equal((4, 2), Size(giant));
        Assert.Equal((8, 6), Size(graaz));
        Assert.False(BlockLegality.CanBlock(wall, giant, out _));
        await Attach(game, game.Bob, "Kenrith's Transformation", wall);
        Assert.True(BlockLegality.CanBlock(wall, giant, out _));
        game.Script(game.Alice).QueueAttackers(_ => Request(game, game.Alice).Repair(CombatPlan.None));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(wall, giant)]));
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(3, attacks.Count);
        Assert.Equal(20 - 8 - 6, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, giant.Zone);
        Assert.Equal(ZoneType.Graveyard, wall.Zone);
    }

    // CR 506.5, 508.1d. Nothing can attack beside it, so the offer does not mark it as one that must attack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatMustStayHomeIsNotOfferedAsOneThatMustAttack(int seats)
    {
        var table = Table(seats, new(Battlefield: ["Mogg Flunkies"]), new(Battlefield: ["Angler Turtle"]));
        using var game = table.Facade;
        var seen = false;
        await Play(table, 1, async prompt =>
        {
            if (prompt.AttackOptions is null) return false;
            seen = true;
            var option = Assert.Single(prompt.AttackOptions);
            Assert.True(option.CantAttackAlone);
            Assert.False(option.MustAttack);
            Assert.Equal(0, prompt.RequirementsToObey);
            Assert.Contains("506.5", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Submit(table, prompt, new DeclareAttackersCommand([new(option.AttackerId, table.Bob.Id)])))).Message);
            await Submit(table, prompt, new DeclareAttackersCommand([]));
            return true;
        });
        Assert.True(seen);
    }

    // Whole games between bots with the three cards beside taxes, restrictions, copies and types.
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public async Task BotsFinishTheirTurnsWithEveryRequirementInPlay(int seats, int seed)
    {
        string[] deck = [.. Enumerable.Repeat("Mountain", 12), .. Enumerable.Repeat("Raging Goblin", 10),
            .. Enumerable.Repeat("Bloodshed Fever", 6), .. Enumerable.Repeat("Mogg Flunkies", 6), .. Enumerable.Repeat("Hill Giant", 6)];
        TestSeat Seat() => new(Deck: deck);
        using var faults = EngineDiagnostics.Collect();
        using var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null, seed: seed);
        Put(game, game.Alice, Graaz);
        Put(game, game.Alice, "Propaganda");
        Put(game, game.Alice, "Mogg Flunkies");
        Put(game, game.Bob, "Angler Turtle");
        Put(game, game.Bob, "Woodland Changeling");
        Put(game, game.Bob, "Jace Beleren");
        foreach (var (player, i) in game.Players.Select((p, i) => (p, i)))
            game.SetAgent(player, BotSeat.Create(player, "Default", seed + i));
        var attacks = game.Record<CreatureAttacksEvent>();
        var result = await game.PlayFromStartAsync(game.Alice, turns: seats * 4).WaitAsync(HangGuard.Bound);
        Assert.True(result.TurnsPlayed >= 1);
        Assert.NotEmpty(attacks);
        Assert.Contains(attacks, a => a.Attacker.Name == Graaz);
        Assert.Empty(faults.Faults);
    }
}
