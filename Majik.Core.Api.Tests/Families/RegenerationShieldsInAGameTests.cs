using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5906 — the rules of the regeneration shield a printed "{cost}: Regenerate this creature." makes (CR 701.19a, 614.8), played
/// with printed cards: how long it lasts, what it replaces and what it does not, what survives it, and what a copy, a control
/// change, the object leaving and a third seat do to it. The family's proof over every card is
/// <see cref="RegenerateSelfLineProofTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class RegenerationShieldsInAGameTests
{
    private const string Skeletons = "Drudge Skeletons";   // 1/1, {B}
    private const string Troll = "Uthden Troll";           // 2/2, {R}

    private static TestGame Game(params string[] deck) => new(new TestSeat(Deck: deck), new TestSeat(Deck: deck));

    private static TestGame ThreeSeats() => new(new TestSeat(), new TestSeat(), new TestSeat());

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static ActivatedAbility Regeneration(Permanent creature) =>
        creature.Abilities.OfType<ActivatedAbility>().Should().ContainSingle($"{creature.Name} prints one regeneration ability").Which;

    private static async Task Shield(TestGame game, Player player, Permanent creature, string mana, ActivatedAbility? ability = null)
    {
        game.AddMana(player, mana);
        (await game.ActivateAsync(player, ability ?? Regeneration(creature))).Should().BeTrue($"{creature.Name} is activated");
        await game.ResolveAsync();
    }

    private static async Task Destroy(TestGame game, Player caster, Permanent creature, string spell = "Murder", string mana = "1BB")
    {
        await ScenarioKit.Cast(game, caster, spell, mana, creature);
        await game.ResolveAsync();
    }

    private static void Flicker(TestGame game, Permanent creature)
    {
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(creature, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield);
        }
    }

    private static void Survives(Permanent creature, int shields = 0)
    {
        creature.Zone.Should().Be(ZoneType.Battlefield, $"{creature.Name} is regenerated (CR 701.19a)");
        creature.IsTapped.Should().BeTrue("regenerating taps it");
        ((Creature)creature).Damage.Should().Be(0, "regenerating removes all damage from it");
        creature.RegenerationShieldCount.Should().Be(shields);
    }

    // 1 — CR 701.19a, 704.5g: each shield is used once, by the lethal-damage check and by a destroy effect alike.
    [Fact]
    public async Task TwoShields_SurviveLethalDamageAndThenADestroy_AndNotAThird()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge, "Lightning Bolt", "R");
        drudge.Zone.Should().Be(ZoneType.Battlefield);
        drudge.RegenerationShieldCount.Should().Be(1);
        await Destroy(game, game.Bob, drudge);
        Survives(drudge);
        await Destroy(game, game.Bob, drudge);

        drudge.Zone.Should().Be(ZoneType.Graveyard, "no shield is left");
    }

    // 2 — CR 514.2: the cleanup step ends the shields.
    [Fact]
    public async Task Shields_AreRemovedAtCleanup()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        for (var i = 0; i < 3; i++) await Shield(game, game.Alice, drudge, "B");
        await Destroy(game, game.Bob, drudge);
        drudge.RegenerationShieldCount.Should().Be(2);

        await game.PlayOnAsync(game.Alice, 1, 1);

        drudge.RegenerationShieldCount.Should().Be(0, "\"this turn\" has ended");
        await Destroy(game, game.Bob, drudge);
        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 3 — CR 514.2: a shield made in an opponent's end step is gone by your upkeep.
    [Fact]
    public async Task AShieldMadeInTheOpponentsEndStep_IsGoneOnYourTurn()
    {
        string[] deck = ["Swamp", "Swamp", "Swamp", "Swamp"];
        using var game = Game(deck);
        var drudge = Put(game, game.Alice, Skeletons);
        game.AddMana(game.Alice, "B");
        var made = 0;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            made++;
            return new PriorityAction.ActivateAbility(Regeneration(drudge), []);
        });
        game.SetTurn(game.Bob);
        // The mana stays in the pool only to the end of a step: a Swamp pays in the end step.
        game.Place(game.Alice, "Swamp");

        await game.RunTurnAsync(game.Bob, 2);
        made.Should().Be(1, "it was activated in Bob's end step");

        game.SetTurn(game.Alice, StepStateType.Upkeep, 3);
        await Destroy(game, game.Bob, drudge);
        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 4 — CR 704.5h, 701.19a: a deathtouch mark does not destroy the regenerated creature again.
    [Fact]
    public async Task DeathtouchDamage_IsRegenerated_AndDoesNotDestroyItAgain()
    {
        using var game = Game();
        var troll = Put(game, game.Alice, Troll);
        var rats = Put(game, game.Bob, "Typhoid Rats");
        game.AddMana(game.Alice, "R");
        game.Place(game.Alice, "Mountain");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.ActivateAbility(Regeneration(troll), []));
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration((Creature)troll, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration((Creature)rats, (Creature)troll)]));

        await game.PlayOnAsync(game.Alice, 1, 1);

        troll.Zone.Should().Be(ZoneType.Battlefield);
        troll.RegenerationShieldCount.Should().Be(0);
        game.CheckStateBasedActions();
        troll.Zone.Should().Be(ZoneType.Battlefield, "the deathtouch mark went with the damage (CR 704.5h)");
        rats.Zone.Should().Be(ZoneType.Graveyard, "the Troll dealt its damage");
    }

    // 5 — CR 701.19, 701.8: "can't be regenerated" destroys, and the shield is not used.
    [Theory]
    [InlineData("Terminate", "BR")]
    [InlineData("Putrefy", "1BG")]
    public async Task ADestroyThatForbidsRegeneration_Destroys(string spell, string mana)
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge, spell, mana);

        drudge.Zone.Should().Be(ZoneType.Graveyard);
        drudge.IsTapped.Should().BeFalse("the shield was not used");
    }

    // 5 — the same for a destroy of all creatures.
    [Fact(Skip = "Blocked by Majik-Gaming/majik#3939")]
    public async Task ASweeperThatForbidsRegeneration_Destroys()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await ScenarioKit.Cast(game, game.Alice, "Wrath of God", "2WW");
        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 6 — CR 701.21a: sacrificing is not destroying.
    [Fact]
    public async Task AShieldedCreature_IsStillSacrificed()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await ScenarioKit.Cast(game, game.Bob, "Diabolic Edict", "1B", game.Alice);
        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 7 — CR 704.5f: toughness 0 puts it into the graveyard, not by destruction.
    [Fact]
    public async Task AShieldedCreature_WithNoToughness_Dies()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge, "Tragic Slip", "B");

        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 8 — CR 406, 701.19a: exile is not destruction.
    [Fact]
    public async Task AShieldedCreature_IsExiled()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge, "Swords to Plowshares", "W");

        drudge.Zone.Should().Be(ZoneType.Exile);
    }

    // 9 — CR 702.12b: an indestructible permanent is not destroyed, so no shield is used.
    [Fact]
    public async Task AnIndestructibleShieldedCreature_KeepsItsShield()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");
        // The only other creature is chosen as the Bodyguard enters; sacrificing it makes that creature indestructible.
        var guard = (Permanent)await game.EnterAsync(game.Alice, "Dauntless Bodyguard");
        (await game.ActivateAsync(game.Alice, guard.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Alice, "Day of Judgment", "2WW");
        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Battlefield);
        drudge.IsTapped.Should().BeFalse("no shield was used");
        drudge.RegenerationShieldCount.Should().Be(1);
    }

    // 10 — CR 506.4, 509.1h, 510.1: a creature that regenerates from first-strike damage leaves combat before it deals its own.
    [Fact]
    public async Task RegeneratedFromFirstStrikeDamage_ItDealsNoCombatDamage_AndTheAttackerStaysBlocked()
    {
        using var game = Game("Swamp", "Swamp");
        var troll = Put(game, game.Alice, Troll);
        var knight = (Creature)Put(game, game.Bob, "Youthful Knight");
        game.AddMana(game.Alice, "R");
        game.Place(game.Alice, "Mountain");
        game.SetTurn(game.Bob);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.ActivateAbility(Regeneration(troll), []));
        game.Script(game.Bob).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(knight, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration((Creature)troll, knight)]));

        await game.PlayOnAsync(game.Bob, 2, 2);

        troll.Zone.Should().Be(ZoneType.Battlefield);
        troll.RegenerationShieldCount.Should().Be(0, "the first strike damage was lethal and the shield was used");
        knight.Zone.Should().Be(ZoneType.Battlefield, "the Troll left combat before it dealt damage (CR 506.4)");
        game.Alice.LifeTotal.Should().Be(20, "the attacker stays blocked (CR 509.1h)");
    }

    // 11 — CR 701.19a: already tapped, it stays tapped.
    [Fact]
    public async Task AnAlreadyTappedCreature_StaysTapped()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        drudge.Tap();
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge);

        Survives(drudge);
    }

    // 12 — CR 700.4, 614.8: regeneration is not dying.
    [Fact]
    public async Task ARegeneratedCreature_DidNotDie()
    {
        using var game = Game();
        Put(game, game.Alice, "Bastion of Remembrance");
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");

        await Destroy(game, game.Bob, drudge);

        drudge.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(20, "nothing died (CR 700.4)");
    }

    // 12 — CR 702.15b: lifelink damage was dealt before the creature regenerated.
    [Fact]
    public async Task ALifelinkSourceThatDealtTheLethalDamage_StillGainsLife()
    {
        using var game = Game();
        var troll = Put(game, game.Alice, Troll);
        var child = Put(game, game.Bob, "Child of Night");
        game.AddMana(game.Alice, "R");
        game.Place(game.Alice, "Mountain");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.ActivateAbility(Regeneration(troll), []));
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration((Creature)troll, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration((Creature)child, (Creature)troll)]));

        await game.PlayOnAsync(game.Alice, 1, 1);

        troll.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(22);
    }

    // 13 — CR 603.10a, 701.8: one destroy of many, one shielded; only the other dies.
    [Fact]
    public async Task OneDestroyOfAllCreatures_TakesTheUnshieldedOne_AndTheShieldedOneStays()
    {
        using var game = Game();
        Put(game, game.Alice, "Bastion of Remembrance");
        var drudge = Put(game, game.Alice, Skeletons);
        var troll = Put(game, game.Alice, Troll);
        await Shield(game, game.Alice, drudge, "B");

        await ScenarioKit.Cast(game, game.Alice, "Day of Judgment", "2WW");
        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Battlefield);
        troll.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(19, "exactly one creature died");
        game.Alice.LifeTotal.Should().Be(21);
    }

    // 14 — CR 602.1: each of Jungle Troll's lines makes a shield.
    [Fact]
    public async Task EachOfTwoPrintedLines_MakesAShield()
    {
        using var game = Game();
        var troll = Put(game, game.Alice, "Jungle Troll");
        var lines = troll.Abilities.OfType<ActivatedAbility>().ToList();
        lines.Should().HaveCount(2, "Jungle Troll prints the line with {R} and with {G}");
        await Shield(game, game.Alice, troll, "R", lines.Single(a => a.Label!.StartsWith("{R}", StringComparison.Ordinal)));
        await Shield(game, game.Alice, troll, "G", lines.Single(a => a.Label!.StartsWith("{G}", StringComparison.Ordinal)));
        troll.RegenerationShieldCount.Should().Be(2);

        await Destroy(game, game.Bob, troll);
        await Destroy(game, game.Bob, troll);

        troll.Zone.Should().Be(ZoneType.Battlefield);
    }

    // 15 — CR 107.4h, 107.4e, 107.4c: {S}, hybrid and {C} are paid by exactly what may pay them.
    [Theory]
    [InlineData("Rimebound Dead", "Swamp", false)]
    [InlineData("Rimebound Dead", "Snow-Covered Swamp", true)]
    [InlineData("Odious Trow", "Forest,Forest", true)]
    [InlineData("Odious Trow", "Swamp,Swamp", true)]
    [InlineData("Odious Trow", "Mountain,Mountain", false)]
    [InlineData("Birthing Hulk", "Forest,Forest", false)]
    [InlineData("Birthing Hulk", "Wastes,Forest", true)]
    public async Task TheCostIsPaidOnlyByManaThatMayPayIt(string creature, string lands, bool activates)
    {
        using var game = Game();
        var card = Put(game, game.Alice, creature);
        var placed = lands.Split(',').Select(land => Put(game, game.Alice, land)).ToList();

        var done = await game.ActivateAsync(game.Alice, Regeneration(card));
        await game.ResolveAsync();

        done.Should().Be(activates);
        card.RegenerationShieldCount.Should().Be(activates ? 1 : 0);
        placed.Count(l => l.IsTapped).Should().Be(activates ? placed.Count : 0, "a refused activation spends nothing");
    }

    // 16 — CR 602.2, 701.19a: the controller activates, not the owner.
    [Fact]
    public async Task AStolenCreature_IsActivatedByItsController_AndNotOfferedToItsOwner()
    {
        using var game = Game();
        var drudge = ScenarioKit.Steal(game, game.Alice, game.Bob, Skeletons);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Swamp");
        using (game.Game.EnterScope())
        {
            PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).ActivatableAbilities
                .Should().NotContain(a => a.PermanentInstanceId == drudge.InstanceId, "only its controller may activate (CR 602.2)");
        }

        await Shield(game, game.Bob, drudge, "B");
        await Destroy(game, game.Alice, drudge);

        Survives(drudge);
        drudge.Controller.Should().BeSameAs(game.Bob);
    }

    // 17 — CR 707.2, 400.7: a copy activates its own ability and its shield is its own.
    [Theory]
    [InlineData("token")]
    [InlineData("Clone")]
    public async Task ACopy_MakesItsOwnShield(string kind)
    {
        using var game = Game();
        var original = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, original, "B");
        original.IsTapped.Should().BeFalse("making a shield is not regenerating (CR 701.19c)");
        Permanent copy;
        if (kind == "token")
        {
            using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        }
        else
        {
            game.Script(game.Alice).QueueFromPile(original);
            copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        }

        copy.RegenerationShieldCount.Should().Be(0, "a shield is not a copiable value (CR 613.1a, 707.2)");
        await Shield(game, game.Alice, copy, "B");
        await Destroy(game, game.Bob, original);
        Survives(original);
        await Destroy(game, game.Bob, original);
        original.Zone.Should().Be(ZoneType.Graveyard, "the shield is the copy's");
        await Destroy(game, game.Bob, copy);

        Survives(copy);
    }

    // 18 — CR 400.7, 113.7a: the source leaves before the ability resolves; the returned object is new.
    [Fact]
    public async Task TheSourceExiledAndReturnedBeforeResolution_HasNoShield()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");
        drudge.RegenerationShieldCount.Should().Be(1);
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, Regeneration(drudge))).Should().BeTrue();

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(drudge, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(drudge, ZoneType.Exile, ZoneType.Battlefield);
        }

        drudge.RegenerationShieldCount.Should().Be(0, "the existing shield left with the old object (CR 400.7)");
        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Battlefield);
        drudge.RegenerationShieldCount.Should().Be(0, "it is a new object (CR 400.7)");
        await Destroy(game, game.Bob, drudge);
        drudge.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 18 — CR 113.7a: the source dies before resolution; the ability resolves and does nothing.
    [Fact]
    public async Task TheSourceDyingBeforeResolution_IsNoFault()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, Regeneration(drudge))).Should().BeTrue();
        ScenarioKit.Leave(game, drudge);

        await game.ResolveAsync();

        drudge.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // 25 — CR 400.7, the factory cards: their own abilities shield the object they were activated on, not a new one.
    [Theory]
    [InlineData("Blight Mamba", "1G")]
    [InlineData("Lotleth Troll", "B")]
    [InlineData("Mortivore", "B")]
    [InlineData("Restless Bones", "1B")]
    [InlineData("River Boa", "G")]
    [InlineData("Skithiryx, the Blight Dragon", "BB")]
    [InlineData("Twisted Abomination", "B")]
    public async Task AFactoryCardsAbility_FollowsTheRegenerationRules(string card, string mana)
    {
        using var game = Game();
        // Mortivore is as large as the graveyards' creature cards.
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var creature = Put(game, game.Alice, card);
        game.AddMana(game.Alice, mana);
        var regenerate = creature.Abilities.OfType<ActivatedAbility>()
            .Where(a => a.Effects.Any(e => e.Description.Contains("egenerate", StringComparison.Ordinal)))
            .Should().ContainSingle($"{card} prints a regeneration ability").Which;
        (await game.ActivateAsync(game.Alice, regenerate)).Should().BeTrue();

        Flicker(game, creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.RegenerationShieldCount.Should().Be(0, "it is a new object (CR 400.7)");
    }

    // CR 701.19a — Twisted Abomination's "{B}: Regenerate this creature.": damaged and then destroyed, it stays.
    [Fact]
    public async Task TwistedAbomination_Regenerates_TappedAndWithNoDamage()
    {
        using var game = Game();
        var abomination = Put(game, game.Alice, "Twisted Abomination");
        await Destroy(game, game.Bob, abomination, "Shock", "R");
        ((Creature)abomination).Damage.Should().Be(2);
        game.AddMana(game.Alice, "B");
        var regenerate = abomination.Abilities.OfType<ActivatedAbility>()
            .Where(a => a.Label == "{B}: Regenerate this creature.").Should().ContainSingle().Which;
        (await game.ActivateAsync(game.Alice, regenerate)).Should().BeTrue();
        await game.ResolveAsync();

        await Destroy(game, game.Bob, abomination);

        Survives(abomination);
    }

    // CR 400.7, 613.1f — the ability Agatha's Soul Cauldron grants: re-sourced from a card read from its text (Drudge
    // Skeletons) or built by a factory (River Boa), and rebuilt from the text of a line the engine reads no other way
    // (Dimir House Guard). It shields the bearer, and not the object the bearer is after it left and came back.
    [Theory]
    [InlineData("Drudge Skeletons", "B")]
    [InlineData("River Boa", "G")]
    [InlineData("Dimir House Guard", "")]
    public async Task ACauldronsBearer_FlickeredInResponse_HasNoShield(string card, string mana)
    {
        using var game = Game();
        var cauldron = Put(game, game.Alice, "Agatha's Soul Cauldron");
        var bearer = Put(game, game.Alice, "Grizzly Bears");
        var exiled = game.Place(game.Alice, card, ZoneType.Graveyard);
        var exile = cauldron.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Alice, exile, exiled, bearer)).Should().BeTrue();
        await game.ResolveAsync();
        var granted = bearer.Abilities.OfType<ActivatedAbility>().Where(a => a.GrantedFrom is not null)
            .Should().ContainSingle($"the bearer has {card}'s ability").Which;
        await Activate();
        await game.ResolveAsync();
        bearer.RegenerationShieldCount.Should().Be(1, "the granted ability shields the bearer");

        await Activate();
        Flicker(game, bearer);
        await game.ResolveAsync();

        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.RegenerationShieldCount.Should().Be(0, "it is a new object (CR 400.7)");

        // The cost: the mana, or for Dimir House Guard's "Sacrifice a creature" one of the others.
        async Task Activate()
        {
            if (mana.Length > 0) game.AddMana(game.Alice, mana);
            else
            {
                var fodder = Put(game, game.Alice, "Memnite");
                game.Script(game.Alice).QueueFromBattlefield(fodder);
            }

            (await game.ActivateAsync(game.Alice, granted)).Should().BeTrue();
        }
    }

    // 19 — CR 102.3: at three seats the third's shield works and the second is not touched.
    [Fact]
    public async Task AtThreeSeats_TheThirdSeatsShieldWorks_AndNoOtherSeatChanges()
    {
        using var game = ThreeSeats();
        var drudge = Put(game, game.Carol, Skeletons);
        var before = Snapshot.Of(game);
        await Shield(game, game.Carol, drudge, "B");

        await Destroy(game, game.Alice, drudge);

        Survives(drudge);
        ScenarioKit.Unchanged(before, Snapshot.Of(game), 1);
        game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Murder");
    }

    // 20 — CR 800.4a: the controller leaves with the ability on the stack.
    [Fact]
    public async Task TheControllerLeavingWithTheAbilityOnTheStack_TakesItAndTheCreatureOut()
    {
        using var game = ThreeSeats();
        var drudge = Put(game, game.Carol, Skeletons);
        game.AddMana(game.Carol, "B");
        (await game.ActivateAsync(game.Carol, Regeneration(drudge))).Should().BeTrue();
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);

        await game.ResolveAsync();

        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Carol.HasLost.Should().BeTrue();
        drudge.Zone.Should().NotBe(ZoneType.Battlefield);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(17, "the other two seats play on");
    }

    // 21 — a copy of the game has its own shields.
    [Fact]
    public async Task ACopyOfTheGame_UsesItsOwnShield()
    {
        using var game = Game();
        var drudge = Put(game, game.Alice, Skeletons);
        await Shield(game, game.Alice, drudge, "B");
        var scripts = new Dictionary<Player, ScriptedAgent>();
        var sandbox = SandboxGame.From(game.Players, new GameRandom(7),
            player => scripts[player] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        using var scope = sandbox.Driver.Open();
        var copy = (Permanent)sandbox.State.CardMap[drudge.InstanceId];
        var (alice, bob) = (sandbox.State.Players.Single(p => p.Id == game.Alice.Id), sandbox.State.Players.Single(p => p.Id == game.Bob.Id));
        sandbox.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
        copy.RegenerationShieldCount.Should().Be(1, "the copy has the shield");
        var murder = sandbox.Game.CreateCard(bob, "Murder");
        sandbox.Game.Place(bob, murder, ZoneType.Hand);
        StartingMana.AddManaToPool(bob, Core.ValueObjects.ManaCost.Parse("1BB"));
        scripts[bob].QueueTargets([copy]);

        (await sandbox.Driver.ActAsync(bob, new PriorityAction.CastSpell(murder, []))).Should().BeTrue();
        await sandbox.Driver.PriorityRoundAsync();

        copy.Zone.Should().Be(ZoneType.Battlefield, "the copy's shield was used");
        copy.RegenerationShieldCount.Should().Be(0);
        drudge.RegenerationShieldCount.Should().Be(1, "the game copied keeps its shield");
    }

    // 22 — a replay of a game in which a shield was made and used ends in the same state.
    [Fact]
    public async Task ASavedGame_WithAShieldMadeAndUsed_ReplaysToTheSameState()
    {
        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Skeletons, "Swamp"]),
            new Seat(Hand: ["Murder"], Battlefield: ["Swamp", "Swamp", "Swamp"])).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var original = Position();
        Regeneration((Permanent)original.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Skeletons));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(31)).WaitAsync(HangGuard.Bound);
        var (activated, cast) = (false, false);
        while (true)
        {
            var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var actions = p.LegalActions;
            GameCommand answer = new PassPriorityCommand();
            if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
            else if (p.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))) answer = new DeclareAttackersCommand([]);
            else if (p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                answer = new ChooseTargetsCommand([original.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Skeletons).InstanceId]);
            else if (p.ManaPayment is not null) answer = new ChooseManaCommand([]);
            else if (!activated && p.PlayerId == original.Alice.Id && actions?.ActivatableAbilities.FirstOrDefault(a => a.Kind == "Activated") is { } ability)
            {
                activated = true;
                answer = new ActivateAbilityCommand(ability.PermanentInstanceId, ability.AbilityId);
            }
            else if (activated && !cast && original.LiveStack.Count == 0 && p.PlayerId == original.Bob.Id
                && original.Bob.Zones.Hand.GetCards().SingleOrDefault(c => c.Name == "Murder") is { } murder
                && actions?.CastableCardIds.Contains(murder.InstanceId) == true)
            {
                cast = true;
                answer = new CastSpellCommand(murder.InstanceId, [], null, null);
            }
            else if (cast && original.LiveStack.Count == 0) break;
            await original.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var skeletons = (Permanent)original.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Skeletons);
        skeletons.IsTapped.Should().BeTrue("the shield was used");
        skeletons.RegenerationShieldCount.Should().Be(0);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);

        Fingerprint(replay).Should().Be(Fingerprint(original));

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    // 23 — CR 708.2: face down it has no abilities of its own; face up it has its regeneration.
    [Fact]
    public async Task AFaceDownCard_HasNoRegeneration_UntilItIsTurnedFaceUp()
    {
        using var game = Game("Kin-Tree Warden", "Swamp");
        await game.EnterAsync(game.Alice, "Cryptic Coat");
        await game.ResolveAsync();
        var faceDown = game.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Single();
        faceDown.Abilities.OfType<ActivatedAbility>().Where(a => a is not FaceDownActivatedAbility)
            .Should().BeEmpty("a face-down permanent has no abilities of its card (CR 708.2)");

        game.AddMana(game.Alice, "G");
        (await game.ActivateAsync(game.Alice, faceDown.Abilities.OfType<FaceDownActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        var warden = (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Kin-Tree Warden");

        await Shield(game, game.Alice, warden, "2");

        warden.RegenerationShieldCount.Should().Be(1);
    }
}
