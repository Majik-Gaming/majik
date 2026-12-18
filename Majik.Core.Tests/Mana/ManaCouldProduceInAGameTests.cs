using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// CR 106.7 — what a permanent could produce, read by every "mana of any
/// color (or type) that a land … could produce" ability. Each case asserts the
/// exact set of types that can be made now (#6520, #5590).
/// </summary>
[Trait("Color", "C")]
public sealed class ManaCouldProduceInAGameTests : IDisposable
{
    private readonly TestGame _game = new();

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;

    public void Dispose() => _game.Dispose();

    /// <summary>The types <paramref name="card"/>'s mana abilities can make
    /// now, in WUBRGC order.</summary>
    private static string Usable(TestGame game, ICard card)
    {
        using var scope = game.Game.EnterScope();
        var permanent = (Permanent)card;
        var made = EffectiveManaAbilities
            .For(permanent, game.Services.Effects, permanent.Controller, game.Players)
            .Where(ability => ability.CanActivate())
            .Select(ability => ability.ManaGenerated)
            .ToList();
        return string.Concat(
            made.Any(m => m.White > 0) ? "W" : "",
            made.Any(m => m.Blue > 0) ? "U" : "",
            made.Any(m => m.Black > 0) ? "B" : "",
            made.Any(m => m.Red > 0) ? "R" : "",
            made.Any(m => m.Green > 0) ? "G" : "",
            made.Any(m => m.Generic > 0) ? "C" : "");
    }

    private string Usable(ICard card) => Usable(_game, card);

    private static void AssertEachMakesOne(TestGame game, ICard card)
    {
        using var scope = game.Game.EnterScope();
        ((Permanent)card).Abilities.OfType<ManaAbility>().Where(a => a.CanActivate())
            .Should().OnlyContain(a => a.ManaGenerated.TotalValue == 1);
    }

    // ── 1–3: the scope, and colors against types ────────────────────────

    [Theory] // 1
    [InlineData("Exotic Orchard")]
    [InlineData("Quirion Explorer")]
    [InlineData("Sylvok Explorer")]
    [InlineData("Fellwar Stone")]
    public void AnOpponentsForest_GivesOnlyGreen(string source)
    {
        var card = _game.Place(Alice, source);
        _game.Place(Bob, "Forest");
        _game.Place(Alice, "Mountain");

        Usable(card).Should().Be("G");
    }

    [Theory] // 3
    [InlineData("Exotic Orchard", "")]
    [InlineData("Fellwar Stone", "")]
    public void AnOpponentsWastes_GivesNoColor(string source, string expected)
    {
        var card = _game.Place(Alice, source);
        _game.Place(Bob, "Wastes");

        Usable(card).Should().Be(expected);
    }

    [Theory] // 3
    [InlineData("Reflecting Pool")]
    [InlineData("Naga Vitalist")]
    public void YourWastes_GivesColorless_AsAType(string source)
    {
        var card = _game.Place(Alice, source);
        _game.Place(Alice, "Wastes");
        _game.Place(Bob, "Forest");

        Usable(card).Should().Be("C");
    }

    [Fact]
    public void HarvesterDruid_ReadsYourLandsColors()
    {
        var druid = _game.Place(Alice, "Harvester Druid");
        _game.Place(Alice, "Wastes");
        _game.Place(Alice, "Mountain");
        _game.Place(Bob, "Forest");

        Usable(druid).Should().Be("R");
    }

    [Fact]
    public void GondGate_WhoseWordingIsNotBuilt_NeverOffersFiveColors()
    {
        var gate = _game.Place(Alice, "Gond Gate");
        _game.Place(Alice, "Forest");

        Usable(gate).Should().NotContainAny("W", "U", "B", "R", "G");
    }

    // CR 106.7 — what counts is the land's ability, not its name: a land named as the Pool that only adds {G}
    // is a source like any other, for the built card and for one bound from its text.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALandNamedReflectingPool_IsReadByItsAbilities(bool boundFromText)
    {
        ICard pool;
        if (boundFromText)
        {
            var land = new Land("Reflecting Pool");
            OracleManaBinder.Bind(land, EmbeddedCardRepository.Shared.GetByName("Reflecting Pool")!, Alice);
            pool = _game.Place(Alice, land);
        }
        else pool = _game.Place(Alice, "Reflecting Pool");
        var namesake = _game.Place(Alice, new Land("Reflecting Pool"));
        namesake.AddAbility(new ManaAbility(namesake, Alice, ManaCost.Parse("{G}")));

        Usable(pool).Should().Be("G");
    }

    // ── 4: multi-mana outputs (#5590) ───────────────────────────────────

    [Fact]
    public void ThePool_ReadsATwoGreenLand()
    {
        var pool = _game.Place(Alice, "Reflecting Pool");
        var grove = _game.Place(Alice, new Land("Double Grove"));
        grove.AddAbility(new ManaAbility(grove, Alice, ManaCost.Parse("{G}{G}")));

        Usable(pool).Should().Be("G");
        AssertEachMakesOne(_game, pool);
    }

    [Theory]
    [InlineData("Simic Growth Chamber", "UG")]
    [InlineData("Ancient Tomb", "C")]
    public void ThePool_ReadsEveryTypeOfAMultiManaOutput(string land, string expected)
    {
        var pool = _game.Place(Alice, "Reflecting Pool");
        _game.Place(Alice, land);

        Usable(pool).Should().Be(expected);
        AssertEachMakesOne(_game, pool);
    }

    // ── 5–6: tapped, costs, conditions, amounts ─────────────────────────

    [Fact]
    public void ATappedLand_StillCounts()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        ((Permanent)_game.Place(Bob, "Forest")).Tap();

        Usable(orchard).Should().Be("G");
    }

    [Fact]
    public void ALandWhoseAbilityCostsMana_StillCounts()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Shadowblood Ridge");

        Usable(orchard).Should().Be("BR");
    }

    [Fact]
    public void ALandWhoseActivationConditionIsNotMet_StillCounts()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Gloomlake Verge");

        Usable(orchard).Should().Be("UB");
    }

    [Fact]
    public void CabalCoffers_CouldProduceOnlyWhatItWouldMake()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Cabal Coffers");

        Usable(orchard).Should().BeEmpty();

        _game.Place(Bob, "Swamp");

        Usable(orchard).Should().Be("B");
    }

    // ── 7–8: reflecting lands that read each other ──────────────────────

    [Fact]
    public void TwoPoolsAlone_CouldProduceNothing()
    {
        var first = _game.Place(Alice, "Reflecting Pool");
        var second = _game.Place(Alice, "Reflecting Pool");

        Usable(first).Should().BeEmpty();
        Usable(second).Should().BeEmpty();
    }

    [Fact]
    public void AnOrchardOnEachSide_AndNothingElse_CouldProduceNothing()
    {
        var mine = _game.Place(Alice, "Exotic Orchard");
        var theirs = _game.Place(Bob, "Exotic Orchard");

        Usable(mine).Should().BeEmpty();
        Usable(theirs).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChainOfReflectingLands_ReachesTheRealSource(bool sourceFirst)
    {
        // Alice's Orchard reads Bob's Pool, which reads Bob's Orchard, which
        // reads Alice's Forest.
        var placed = new (Player Seat, string Name)[]
        {
            (Alice, "Exotic Orchard"), (Bob, "Reflecting Pool"), (Bob, "Exotic Orchard"), (Alice, "Forest"),
        };
        if (sourceFirst) Array.Reverse(placed);
        var cards = placed.Select(p => _game.Place(p.Seat, p.Name)).ToList();

        foreach (var card in cards.Where(c => c.Name != "Forest"))
            Usable(card).Should().Be("G", card.Name);
    }

    [Fact]
    public void AnOpponentsPoolAndForest_GiveYourOrchardGreen()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        var pool = _game.Place(Bob, "Reflecting Pool");
        _game.Place(Bob, "Forest");

        Usable(orchard).Should().Be("G");
        Usable(pool).Should().Be("G");
    }

    // ── 9: an output that is a condition ────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpponentsCommandTower_GivesItsCommandersColors(bool commander)
    {
        using var game = commander
            ? new TestGame(alice: new(Commanders: ["Krenko, Mob Boss"]),
                bob: new(Commanders: ["Brago, King Eternal"]), format: GameFormat.Commander)
            : new TestGame();
        var orchard = game.Place(game.Alice, "Exotic Orchard");
        game.Place(game.Bob, "Command Tower");

        Usable(game, orchard).Should().Be(commander ? "WU" : "");
    }

    // ── 10–14: type changes, grants, triggers and replacements ──────────

    // A reflecting land would be a Mountain itself, so the readers here are
    // not lands.
    [Theory]
    [InlineData("Fellwar Stone", true)]
    [InlineData("Naga Vitalist", false)]
    public void BloodMoon_ChangesWhatALandCouldProduce(string source, bool opponents)
    {
        var card = _game.Place(Alice, source);
        _game.Place(opponents ? Bob : Alice, "Ancient Tomb");
        _game.Place(Bob, "Blood Moon");

        Usable(card).Should().Be("R");
    }

    [Fact]
    public void Urborg_AddsBlack()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Forest");
        var forest = _game.Game.Players[1].Zones.Battlefield.CardsView[0];
        _game.Enter(Alice, "Urborg, Tomb of Yawgmoth");
        Usable(forest).Should().Be("BG");

        // Urborg's Swamp type is on every land, the opponent's Forest too.
        Usable(orchard).Should().Be("BG");
    }

    [Fact]
    public void ALandThatLostItsAbilities_CouldProduceNothing()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Dryad Arbor");

        Usable(orchard).Should().Be("G");

        _game.Place(Alice, "Dress Down");

        Usable(orchard).Should().BeEmpty();
    }

    [Fact]
    public void AnOpponentsChromaticLantern_GivesAllFiveColors_NeverColorless()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Wastes");
        _game.Place(Bob, "Chromatic Lantern");

        Usable(orchard).Should().Be("WUBRG");
    }

    [Fact]
    public void Overgrowth_IsNotTheLandsAbility()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        var plains = _game.Place(Bob, "Plains");
        ((Permanent)_game.Enter(Bob, "Overgrowth")).AttachTo((Permanent)plains);

        Usable(orchard).Should().Be("W");
    }

    [Fact]
    public void DampingSphere_MakesADualOutputColorless()
    {
        var pool = _game.Place(Alice, "Reflecting Pool");
        var orchard = _game.Place(Bob, "Exotic Orchard");
        _game.Place(Alice, "Azorius Chancery");
        _game.Place(Bob, "Damping Sphere");

        Usable(pool).Should().Be("C");
        Usable(orchard).Should().BeEmpty();
    }

    [Fact]
    public async Task FalseDawn_ChangesWhatItsCastersLandsCouldProduce()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Forest");
        var dawn = _game.Place(Bob, "False Dawn", ZoneType.Hand);
        _game.Place(Bob, "Plains", ZoneType.Library);
        _game.SetTurn(Bob);
        _game.AddMana(Bob, "1W");
        (await _game.CastAsync(Bob, dawn)).Should().BeTrue();
        await _game.ResolveAsync();

        Usable(orchard).Should().Be("W");
    }

    // ── 15–17, 19: control, leaving, copies, new objects ────────────────

    [Fact]
    public void AControlChange_IsReadForTheNewController_AtOnce()
    {
        var orchard = (Permanent)_game.Place(Alice, "Exotic Orchard");
        _game.Place(Alice, "Mountain");
        var forest = (Permanent)_game.Place(Bob, "Forest");
        Usable(orchard).Should().Be("G");

        using (_game.Game.EnterScope()) _game.Services.Effects.Register(ControlEffects.Gain(orchard, Bob));
        Usable(orchard).Should().Be("R");

        using (_game.Game.EnterScope()) _game.Services.Effects.Register(ControlEffects.Gain(forest, Alice));
        Usable(orchard).Should().Be("RG", "Bob's opponent Alice controls the Mountain and the Forest");
    }

    [Fact]
    public async Task APlayerWhoLeaves_TakesTheirLandsTypes()
    {
        using var game = new TestGame(carol: new());
        var orchard = game.Place(game.Alice, "Exotic Orchard");
        game.Place(game.Carol, "Forest");
        Usable(game, orchard).Should().Be("G");

        using (game.Game.EnterScope()) _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();

        game.Carol.HasLost.Should().BeTrue();
        Usable(game, orchard).Should().BeEmpty();
    }

    [Fact]
    public async Task APlayerWhoLeavesWhileAPaymentIsOpen_RefusesTheWholePayment()
    {
        using var game = new TestGame(carol: new());
        var orchard = (Permanent)game.Place(game.Alice, "Exotic Orchard");
        game.Place(game.Carol, "Forest");
        var elves = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        game.Script(game.Alice).QueueMana(request =>
        {
            game.Game.Leave(game.Carol, Majik.Core.Game.LeaveReason.Conceded);
            return request.AnswerFrom([orchard]);
        });

        var cast = () => game.CastAsync(game.Alice, elves);

        await cast.Should().ThrowAsync<CastCancelledException>();
        orchard.IsTapped.Should().BeFalse();
        elves.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public void ACopyOfFellwarStone_ReadsTheOpponentsLands()
    {
        var stone = (Permanent)_game.Place(Alice, "Fellwar Stone");
        var copy = (Permanent)_game.Place(Alice, "Ornithopter");
        _game.Place(Bob, "Forest");
        using (_game.Game.EnterScope()) CopyEffects.RegisterCopy(_game.Services.Effects, copy, stone);

        Usable(copy).Should().Be("G");
    }

    [Fact]
    public void ALandHasTheAbility_OnlyWhileItIsACopyOfThePool()
    {
        var pool = (Permanent)_game.Place(Alice, "Reflecting Pool");
        var copy = (Permanent)_game.Place(Alice, "Ancient Tomb");
        _game.Place(Alice, "Forest");
        DefinedEffect effect;
        using (_game.Game.EnterScope()) effect = CopyEffects.RegisterCopy(_game.Services.Effects, copy, pool);

        Usable(copy).Should().Be("G");

        using (_game.Game.EnterScope()) _game.Services.Effects.Unregister(effect);

        Usable(copy).Should().Be("C");
        Usable(pool).Should().Be("GC");
    }

    [Fact]
    public void ALandThatLeavesAndReturns_IsReadAsTheNewObject()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        var forest = _game.Place(Bob, "Forest");
        Usable(orchard).Should().Be("G");

        _game.Leave(forest, ZoneType.Exile);
        Usable(orchard).Should().BeEmpty();

        using (_game.Game.EnterScope())
            _game.Services.Zones.MoveCard(forest, ZoneType.Exile, ZoneType.Battlefield, Bob);
        Usable(orchard).Should().Be("G");
    }

    // ── 18: inside one payment ──────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePoolIsPaidFromBeforeItsOnlySourceIsSacrificed(bool altarNamedFirst)
    {
        var pool = (Permanent)_game.Place(Alice, "Reflecting Pool");
        var arbor = (Permanent)_game.Place(Alice, "Dryad Arbor");
        var altar = (Permanent)_game.Place(Alice, "Phyrexian Altar");
        var spell = _game.Place(Alice, new Artifact("Test artifact", "{G}{R}"), ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueManaFrom(altarNamedFirst ? [altar, pool] : [pool, altar]);
        _game.Script(Alice).QueueFromBattlefield(_ => arbor);
        _game.Script(Alice).QueueFromBattlefield(_ => arbor);

        var cast = await _game.CastAsync(Alice, spell);

        cast.Should().BeTrue("the Pool's {G} is made while the Arbor is still there");
        arbor.Zone.Should().Be(ZoneType.Graveyard);
        pool.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThroughAnOpponentsOrchard_TheManaIsMadeBeforeYourLandIsSacrificed(bool altarNamedFirst)
    {
        var mine = (Permanent)_game.Place(Alice, "Exotic Orchard");
        var arbor = (Permanent)_game.Place(Alice, "Dryad Arbor");
        var altar = (Permanent)_game.Place(Alice, "Phyrexian Altar");
        _game.Place(Bob, "Exotic Orchard");
        var spell = _game.Place(Alice, new Artifact("Test artifact", "{G}{R}"), ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueManaFrom(altarNamedFirst ? [altar, mine] : [mine, altar]);
        _game.Script(Alice).QueueFromBattlefield(_ => arbor);
        _game.Script(Alice).QueueFromBattlefield(_ => arbor);

        var cast = await _game.CastAsync(Alice, spell);

        cast.Should().BeTrue("the Orchard's {G} is made while the Arbor is still there to be read through theirs");
        arbor.Zone.Should().Be(ZoneType.Graveyard);
        mine.IsTapped.Should().BeTrue();
    }

    // A source that sacrifices only itself and gives lands nothing leaves
    // what they could produce as it is.
    [Fact]
    public async Task ReflectingLandsBesideALotusPetal_PayTogether()
    {
        var orchard = (Permanent)_game.Place(Alice, "Exotic Orchard");
        var pool = (Permanent)_game.Place(Alice, "Reflecting Pool");
        var petal = (Permanent)_game.Place(Alice, "Lotus Petal");
        _game.Place(Bob, "Forest");
        var spell = _game.Place(Alice, new Artifact("Test artifact", "{G}{G}{W}"), ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueManaFrom([orchard, pool, petal]);

        var cast = await _game.CastAsync(Alice, spell);

        cast.Should().BeTrue();
        orchard.IsTapped.Should().BeTrue();
        pool.IsTapped.Should().BeTrue();
        petal.Zone.Should().Be(ZoneType.Graveyard);
    }

    // Lines the one mechanism does not make yet bind nothing, never five free colors.
    [Theory]
    [InlineData("Incubation Druid")]
    [InlineData("Gond Gate")]
    [InlineData("Plaza of Harmony")]
    [InlineData("Horizon of Progress")]
    public void ALineNotBuiltYet_ReadsNoLands(string name)
    {
        var card = _game.Place(Alice, name);
        _game.Place(Alice, "Forest");

        card.Abilities.OfType<ManaAbility>().Should().OnlyContain(a => a.ManaGenerated.Generic > 0,
            "only a printed {C} line may be there");
    }

    // Agatha's Soul Cauldron hands an exiled creature's line to another: it
    // reads the lands for the one that has it now.
    [Fact]
    public void AGrantedLine_ReadsTheSameLands()
    {
        var bearer = (Permanent)_game.Place(Alice, "Grizzly Bears");
        var druid = _game.Place(Alice, "Harvester Druid", ZoneType.Exile);
        _game.Place(Alice, "Forest");
        using var scope = _game.Game.EnterScope();

        var granted = Majik.Core.CardData.GrantedActivatedAbilities.For(
            [druid], bearer, Alice, druid, new Majik.Core.CardData.EmbeddedCardRepository().GetByName);
        foreach (var ability in granted) bearer.AddAbility(ability);

        Usable(bearer).Should().Be("G");
    }

    // ── 20–21 ───────────────────────────────────────────────────────────

    [Fact]
    public void QuirionExplorer_CannotBeTappedTheTurnItEnters()
    {
        _game.Place(Bob, "Forest");
        var explorer = _game.Enter(Alice, "Quirion Explorer");

        Usable(explorer).Should().BeEmpty();
    }

    [Fact]
    public void StarCompass_ReadsWhatABasicLandCouldProduce_NotItsType()
    {
        var compass = _game.Place(Alice, "Star Compass");
        _game.Place(Alice, "Forest");
        _game.Place(Alice, "Chromatic Lantern");

        Usable(compass).Should().Be("WUBRG");
    }

    [Theory]
    [InlineData("Breeding Pool", "")]
    [InlineData("Forest", "G")]
    public void StarCompass_ReadsOnlyBasicLands(string land, string expected)
    {
        var compass = _game.Place(Alice, "Star Compass");
        _game.Place(Alice, land);

        Usable(compass).Should().Be(expected);
    }

    // ── 25: a simulation fork ───────────────────────────────────────────

    [Fact]
    public void AForkReadsItsOwnBoard()
    {
        var orchard = _game.Place(Alice, "Exotic Orchard");
        var forest = _game.Place(Bob, "Forest");
        var fork = SandboxGame.From(_game.Players, new GameRandom(1), _ => new DeterministicBotAgent(),
            cardRepo: _game.Services.Cards);
        var forkOrchard = (Permanent)fork.State.CardMap[orchard.InstanceId];
        var forkForest = (Permanent)fork.State.CardMap[forest.InstanceId];

        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCard(forkForest, ZoneType.Battlefield, ZoneType.Graveyard,
                fork.State.PlayerFor(Bob));

        using (fork.Game.EnterScope())
            forkOrchard.Abilities.OfType<ManaAbility>().Where(a => a.CanActivate())
                .Should().OnlyContain(a => a.ManaGenerated.IsZero);
        Usable(orchard).Should().Be("G");
    }
}
