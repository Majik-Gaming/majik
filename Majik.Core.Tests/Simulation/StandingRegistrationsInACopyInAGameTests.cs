using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5822 (step 1 of #3696) — a copy of a game, what the bot's search plays, has
/// the game's continuous effects, replacements, event handlers and battlefield
/// registrations: each applies in the copy, and a card that enters or leaves
/// there makes or undoes its own (CR 611.3a, 614, 616.1). CR 400.7 does not
/// apply: a copy is the same game, so nothing is made again with a new stamp
/// (CR 613.7). Three seats throughout.
/// </summary>
[Trait("NotAGuard", "plays its own games; the reflection is in the inventory it compares them by")]
public sealed class StandingRegistrationsInACopyInAGameTests
{
    private readonly TestGame _game = new(
        alice: new(Deck: ["Island", "Island", "Island", "Island"]),
        bob: new(Deck: ["Island", "Island"]),
        carol: new(Deck: ["Island", "Island"]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private static bool Is(Card land, CardSubtype subtype) => CurrentTypes.HasSubtype((Permanent)land, subtype);

    // Regression guard: passes without #5822.
    [Fact]
    public async Task Rule305_7_BloodMoonAppliesInTheCopyAndEndsThereWhenItLeaves()
    {
        var moon = _game.Place(Alice, "Blood Moon");
        var bobs = _game.Place(Bob, "Breeding Pool");
        var carols = _game.Place(Carol, "Hallowed Fountain");
        using var copy = new GameCopy(_game);

        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeTrue();
        Is(copy.Of(carols), CardSubtype.Mountain).Should().BeTrue();

        await copy.MoveAsync(copy.Of(moon), ZoneType.Graveyard);

        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeFalse("Blood Moon left, in the copy");
        Is(copy.Of(carols), CardSubtype.Plains).Should().BeTrue();
        Is(bobs, CardSubtype.Mountain).Should().BeTrue("the game copied still has Blood Moon");
    }

    [Fact]
    public async Task Rule611_3a_BloodMoonEnteringInTheCopyMakesMountainsThereOnly()
    {
        var moon = _game.Place(Alice, "Blood Moon", ZoneType.Hand);
        var bobs = _game.Place(Bob, "Breeding Pool");
        using var copy = new GameCopy(_game);
        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeFalse();

        await copy.MoveAsync(copy.Of(moon), ZoneType.Battlefield);

        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeTrue();
        Is(bobs, CardSubtype.Mountain).Should().BeFalse();
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5773")]
    public async Task Rule611_3a_MagusOfTheMoonEnteringInTheCopyMakesMountainsThereOnly()
    {
        var magus = _game.Place(Alice, "Magus of the Moon", ZoneType.Hand);
        var bobs = _game.Place(Bob, "Breeding Pool");
        using var copy = new GameCopy(_game);
        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeFalse();

        await copy.MoveAsync(copy.Of(magus), ZoneType.Battlefield);

        Is(copy.Of(bobs), CardSubtype.Mountain).Should().BeTrue();
        Is(bobs, CardSubtype.Mountain).Should().BeFalse();
    }

    [Fact]
    public async Task Rule614_LeylineOfTheVoidExilesInTheCopyUntilItsControllerLeaves()
    {
        var leyline = _game.Place(Alice, "Leyline of the Void");
        var bears = _game.Place(Bob, "Grizzly Bears");
        var first = _game.Place(Carol, "Island", ZoneType.Hand);
        var second = _game.Place(Carol, "Island", ZoneType.Hand);
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "R");
        (await _game.CastAsync(Alice, bolt, bears)).Should().BeTrue();
        using var copy = new GameCopy(_game);

        await copy.ResolveAsync();
        copy.Of(bears).Zone.Should().Be(ZoneType.Exile);
        await copy.MoveAsync(copy.Of(first), ZoneType.Graveyard);
        copy.Of(first).Zone.Should().Be(ZoneType.Exile);

        // CR 800.4a — Alice's objects leave the game with Alice.
        using (copy.Game.EnterScope()) copy.Game.Leave(copy.Of(Alice), LeaveReason.Conceded);
        await copy.MoveAsync(copy.Of(second), ZoneType.Graveyard);
        copy.Of(second).Zone.Should().Be(ZoneType.Graveyard);

        leyline.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void Rule614_LaboratoryManiacOnTheBattlefieldReplacesTheCopysDraw()
    {
        _game.Place(Bob, "Laboratory Maniac");
        using var copy = new GameCopy(_game);

        DrawUntilEmptyAndOneMore(copy, Bob);

        copy.Of(Alice).HasLost.Should().BeTrue("Bob wins with Laboratory Maniac");
        copy.Of(Carol).HasLost.Should().BeTrue();
        copy.Of(Bob).HasLost.Should().BeFalse();
        Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task Rule614_LaboratoryManiacEnteringInTheCopyReplacesItsDraw()
    {
        var maniac = _game.Place(Bob, "Laboratory Maniac", ZoneType.Hand);
        using var copy = new GameCopy(_game);

        await copy.MoveAsync(copy.Of(maniac), ZoneType.Battlefield);
        DrawUntilEmptyAndOneMore(copy, Bob);

        copy.Of(Alice).HasLost.Should().BeTrue();
        copy.Of(Bob).HasLost.Should().BeFalse();
        Bob.Zones.Library.GetCards().Should().HaveCount(2, "the game copied drew nothing");
    }

    [Theory(Skip = "Blocked by Majik-Gaming/majik#5773")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rule614_QuantumRiddlerAddsACardToTheCopysDraw(bool entersInTheCopy)
    {
        var riddler = _game.Place(Alice, "Quantum Riddler", entersInTheCopy ? ZoneType.Hand : ZoneType.Battlefield);
        using var copy = new GameCopy(_game);
        if (entersInTheCopy) await copy.MoveAsync(copy.Of(riddler), ZoneType.Battlefield);

        using var scope = copy.Game.EnterScope();
        var drawn = Fx.DrawCards(copy.Of(Alice), 1);

        drawn.Should().HaveCount(2);
    }

    [Fact]
    public async Task Rule614_SolemnityStopsCountersInTheCopyUntilItLeavesThere()
    {
        var solemnity = _game.Place(Alice, "Solemnity");
        using var copy = new GameCopy(_game);

        using (copy.Game.EnterScope()) copy.Of(Bob).AddPoisonCounters(1);
        copy.Of(Bob).PoisonCounters.Should().Be(0);

        await copy.MoveAsync(copy.Of(solemnity), ZoneType.Graveyard);
        using (copy.Game.EnterScope()) copy.Of(Bob).AddPoisonCounters(1);
        copy.Of(Bob).PoisonCounters.Should().Be(1);
        Bob.PoisonCounters.Should().Be(0);
    }

    // Regression guard: passes without #5822.
    [Fact]
    public async Task Rule611_3a_FerocidonDyingInTheCopyAllowsLifeGainThereOnly()
    {
        var ferocidon = _game.Place(Bob, "Rampaging Ferocidon");
        using var copy = new GameCopy(_game);

        using (copy.Game.EnterScope()) copy.Of(Carol).GainLife(3);
        copy.Of(Carol).LifeTotal.Should().Be(20, "players can't gain life");

        await copy.MoveAsync(copy.Of(ferocidon), ZoneType.Graveyard);
        using (copy.Game.EnterScope()) copy.Of(Carol).GainLife(3);
        copy.Of(Carol).LifeTotal.Should().Be(23);

        using (_game.Game.EnterScope()) Carol.GainLife(3);
        Carol.LifeTotal.Should().Be(20, "the game copied still has Rampaging Ferocidon");
    }

    // Regression guard: passes without #5822.
    [Fact]
    public void Rule614_BoonReflectionDoublesLifeGainInTheCopy()
    {
        _game.Place(Alice, "Boon Reflection");
        using var copy = new GameCopy(_game);

        using var scope = copy.Game.EnterScope();
        copy.Of(Alice).GainLife(3);

        copy.Of(Alice).LifeTotal.Should().Be(26);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule614_1c_AkoumRefugePlayedInTheCopyEntersTapped()
    {
        var refuge = _game.Place(Alice, "Akoum Refuge", ZoneType.Hand);
        using var copy = new GameCopy(_game);

        (await copy.ActAsync(Alice, new PriorityAction.PlayLand(copy.Of(refuge)))).Should().BeTrue();

        ((Permanent)copy.Of(refuge)).IsTapped.Should().BeTrue();
        refuge.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task Rule614_TwoExileReplacementsActInTheCopyAsInTheGame()
    {
        _game.Place(Alice, "Leyline of the Void");
        _game.Place(Carol, "Rest in Peace");
        var bears = _game.Place(Bob, "Grizzly Bears");
        using var copy = new GameCopy(_game);

        await copy.MoveAsync(copy.Of(bears), ZoneType.Graveyard);
        _game.Leave(bears, ZoneType.Graveyard);

        copy.Of(bears).Zone.Should().Be(ZoneType.Exile);
        bears.Zone.Should().Be(ZoneType.Exile);
        // Both outcomes are the same, so the game asks nobody; neither does the copy.
        copy.Script(Bob).ReplacementOrdersAsked.Count.Should()
            .Be(_game.Script(Bob).ReplacementOrdersAsked.Count);
    }

    // CR 616.1 — a counter under Hardened Scales and Branching Evolution: the
    // creature's controller orders them, (1 + 1) * 2 = 4 or 1 * 2 + 1 = 3.
    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    public async Task Rule616_1_TheCopyAsksTheControllerToOrderTwoReplacements(int answer, int counters)
    {
        _game.Place(Alice, "Grumgully, the Generous");
        _game.Place(Alice, "Hardened Scales");
        _game.Place(Alice, "Branching Evolution");
        var bears = _game.Place(Alice, "Grizzly Bears", ZoneType.Hand);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueReplacementOrder(answer);

        await copy.MoveAsync(copy.Of(bears), ZoneType.Battlefield);

        copy.Script(Alice).ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        ((Permanent)copy.Of(bears)).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
        copy.Script(Bob).ReplacementOrdersAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task Rule707_2_APermanentThatEnteredAsACopyHasItsReplacementOnce()
    {
        var original = (Permanent)_game.Place(Bob, "Leyline of the Void");
        var copier = (Permanent)_game.Place(Alice, "Copy Enchantment", ZoneType.Hand);
        _game.Script(Alice).QueueFromPile(original);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2U");
        (await _game.CastAsync(Alice, copier)).Should().BeTrue();
        await _game.ResolveAsync();
        var held = _game.Place(Bob, "Island", ZoneType.Hand);
        using var copy = new GameCopy(_game);
        var before = RegistrationInventory.Replacements(copy.Services).ToList();
        before.Should().BeEquivalentTo(RegistrationInventory.Replacements(_game.Services));

        await copy.MoveAsync(copy.Of((Card)copier), ZoneType.Graveyard);

        RegistrationInventory.Replacements(copy.Services).Should().HaveCount(before.Count - 1);
        await copy.MoveAsync(copy.Of(held), ZoneType.Graveyard);
        copy.Of(held).Zone.Should().Be(ZoneType.Graveyard, "Alice's copy of the Leyline is gone");
    }

    // Regression guard: passes without #5822.
    [Fact]
    public void Rule613_7_ACopysEffectsKeepTheirTimestampsAndANewOneIsLater()
    {
        _game.Place(Alice, "Anthem of Champions");
        _game.Place(Bob, "Blood Moon");
        using var copy = new GameCopy(_game);
        var live = RegistrationInventory.Effects(_game.Services).ToList();
        var carried = copy.Services.Effects.RegisteredEffects.Select(e => e.CreatedAt).ToList();

        RegistrationInventory.Effects(copy.Services).Should().Equal(live);
        copy.Place(Alice, "Anthem of Champions", ZoneType.Battlefield);

        var made = copy.Services.Effects.RegisteredEffects.Skip(carried.Count).ToList();
        made.Should().NotBeEmpty();
        made.Should().OnlyContain(e => carried.All(stamp => e.CreatedAt > stamp));
    }

    // Regression guard: passes without #5822.
    [Fact]
    public void Rule108_4_ControlChangedBeforeAndAfterTheCopyIsReadByTheCopysEffect()
    {
        var anthem = _game.Place(Alice, "Anthem of Champions");
        var alices = (Creature)_game.Place(Alice, "Grizzly Bears");
        var bobs = (Creature)_game.Place(Bob, "Grizzly Bears");
        using (_game.Game.EnterScope()) anthem.ChangeController(Bob);
        using var copy = new GameCopy(_game);
        copy.Of(bobs).Power.Should().Be(3);
        copy.Of(alices).Power.Should().Be(2);

        using (copy.Game.EnterScope()) copy.Of(anthem).ChangeController(copy.Of(Carol));
        var carols = (Creature)copy.Place(Carol, "Grizzly Bears", ZoneType.Battlefield);

        carols.Power.Should().Be(3);
        copy.Of(bobs).Power.Should().Be(2);
        bobs.Power.Should().Be(3, "the game copied is unchanged");
    }

    [Fact]
    public async Task ACopyOfACopyHasTheSameRegistrationsAndShareNoneWithIt()
    {
        var anthem = _game.Place(Alice, "Anthem of Champions");
        _game.Place(Alice, "Leyline of the Void");
        _game.Place(Bob, "Blood Moon");
        var swiftspear = _game.Place(Carol, "Monastery Swiftspear");
        var live = RegistrationInventory.Of(_game.Services);
        using var first = new GameCopy(_game);
        using var second = first.Fork();

        RegistrationInventory.Of(first.Services).Should().Equal(live);
        RegistrationInventory.Of(second.Services).Should().Equal(live);

        await first.MoveAsync(first.Of(anthem), ZoneType.Graveyard);

        RegistrationInventory.Of(second.Services).Should().Equal(live);
        RegistrationInventory.Of(_game.Services).Should().Equal(live);
        swiftspear.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>The handler counting Arclight Phoenix's casts is carried. The
    /// trigger that reads the count firing in a copy is #5823.</summary>
    [Fact]
    public async Task Rule603_4_PhoenixsCountOfSpellsGoesOnInTheCopy()
    {
        var phoenix = _game.Place(Alice, "Arclight Phoenix", ZoneType.Graveyard);
        var bolts = Enumerable.Range(0, 3).Select(_ => _game.Place(Alice, "Lightning Bolt", ZoneType.Hand)).ToArray();
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "RR");
        (await _game.CastAsync(Alice, bolts[0], Bob)).Should().BeTrue();
        await _game.ResolveAsync();
        (await _game.CastAsync(Alice, bolts[1], Bob)).Should().BeTrue();
        await _game.ResolveAsync();
        using var copy = new GameCopy(_game);
        var condition = copy.Of(phoenix).Abilities.OfType<TriggeredAbility>().Single().InterveningIf!;
        condition().Should().BeFalse("two instants so far");

        copy.Script(Alice).QueueTargets([copy.Of(Bob)]);
        using (copy.Game.EnterScope()) Majik.TestSupport.StartingMana.AddManaToPool(copy.Of(Alice),
            Majik.Core.ValueObjects.ManaCost.Parse("R"));
        (await copy.ActAsync(Alice, new PriorityAction.CastSpell(copy.Of(bolts[2]), []))).Should().BeTrue();

        condition().Should().BeTrue("the third was cast in the copy");
        phoenix.Abilities.OfType<TriggeredAbility>().Single().InterveningIf!().Should().BeFalse();
    }

    private static void DrawUntilEmptyAndOneMore(GameCopy copy, Player live)
    {
        using var scope = copy.Game.EnterScope();
        var player = copy.Of(live);
        var library = player.Zones.Library.GetCards().Count();
        Fx.DrawCards(player, library);
        Fx.DrawCards(player, 1);
    }
}
