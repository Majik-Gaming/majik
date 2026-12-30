using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DeckCardBehaviour.BuildContextAurasInAGameTests;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5760 (step 2 of #4206) — Cartouche of Solidarity, Spirit Mantle, Tezzeret's Touch and Animate Dead: their
/// static lines are registered through the card build context, so they are made as the Aura enters and gone as it
/// leaves (CR 611.3a, 400.7). Every Aura is cast or entered in a real game.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("what happens to each Aura's effect as it, its host or its controller leaves, changes hands or is copied")]
public sealed class BuildContextCreatureAurasInAGameTests
{
    private const string Cartouche = "Cartouche of Solidarity";
    private const string Mantle = "Spirit Mantle";
    private const string Touch = "Tezzeret's Touch";
    private const string Animate = "Animate Dead";

    /// <summary>Cartouche enchants only its caster's creature.</summary>
    private static Player HostSeat(TestGame game, string aura) => aura == Cartouche ? game.Alice : game.Bob;

    private static Player SecondSeat(TestGame game, string aura) => aura == Cartouche ? game.Alice : game.Carol!;

    private static Permanent Host(TestGame game, Player player, string aura) => aura switch
    {
        Touch => On(game, player, "Ornithopter"),
        Animate => Buried(game, player),
        _ => On(game, player, "Grizzly Bears"),
    };

    private static Permanent Buried(TestGame game, Player owner, string name = "Grizzly Bears") =>
        (Permanent)game.Place(owner, name, ZoneType.Graveyard);

    private static async Task<Permanent> Cast(TestGame game, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WWUUBB");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static void AssertEnchanted(string aura, Permanent host)
    {
        var expected = aura switch { Cartouche or Mantle => (3, 3), Touch => (5, 5), _ => (1, 2) };
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be(expected, $"{aura} is on {host.Name}");
        host.IsEffectivelyCreature().Should().BeTrue();
        CombatAbilities.HasFirstStrike(host).Should().Be(aura == Cartouche);
        ProtectedFrom(host).Should().Equal(aura == Mantle ? ["creatures"] : []);
    }

    private static void AssertPrinted(string aura, Permanent host)
    {
        var expected = aura == Touch ? (0, 2) : (2, 2);
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be(expected, $"{host.Name} is as printed");
        CombatAbilities.HasFirstStrike(host).Should().BeFalse();
        ProtectedFrom(host).Should().BeEmpty();
    }

    private static IEnumerable<string> ProtectedFrom(Permanent permanent) =>
        permanent.Abilities.OfType<ProtectionAbility>().Where(p => p.IsCurrentlyActive).Select(p => p.Quality);

    // ---- X1, B1, B3, B4, B5: cast, at three seats ----

    [Fact]
    [Validates(Cartouche, 1)]
    [Validates(Cartouche, 2)]
    [Validates(Cartouche, 3)]
    public async Task Cartouche_EnchantsOnlyItsCastersCreature_MakesOneWarrior_AndBoostsIt()
    {
        using var game = ThreeSeats();
        var bobs = On(game, game.Bob, "Grizzly Bears");
        var carols = On(game, game.Carol!, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Cartouche, ZoneType.Hand);
        game.AddMana(game.Alice, "WW");

        (await game.CastAsync(game.Alice, aura)).Should().BeFalse("enchant creature you control");
        aura.Zone.Should().Be(ZoneType.Hand);
        var mine = On(game, game.Alice, "Grizzly Bears");
        (await game.CastAsync(game.Alice, aura, mine)).Should().BeTrue();
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(mine);
        AssertEnchanted(Cartouche, mine);
        AssertPrinted(Cartouche, bobs);
        AssertPrinted(Cartouche, carols);
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should()
            .ContainSingle(p => p.IsToken).Subject;
        token.Name.Should().Be("Warrior Token", "CR 111.4");
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
        CurrentCharacteristics.HasSubtype(token, CardSubtype.Warrior).Should().BeTrue();
        CombatAbilities.HasKeyword(token, "Vigilance").Should().BeTrue();
        token.TokenColorsOverride.Should().Equal(Majik.Core.ValueObjects.ManaColor.White);
        game.Bob.Zones.Battlefield.GetCards().Should().ContainSingle();
        game.Carol!.Zones.Battlefield.GetCards().Should().ContainSingle();
    }

    [Fact]
    public async Task Cartouche_GivesFirstStrikeInCombat()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Cartouche], Battlefield: ["Grizzly Bears", "Plains"]),
            new(Battlefield: ["Hill Giant"]), new());
        var aura = table.In(table.Alice, ZoneType.Hand, Cartouche);
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var giant = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(bears.InstanceId);
        table.Blocks.Add((giant.InstanceId, bears.InstanceId));

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));

        table.Problems.Should().BeEmpty();
        giant.Zone.Should().Be(ZoneType.Graveyard, "3 first-strike damage");
        bears.Zone.Should().Be(ZoneType.Battlefield, "the Giant is dead before it would deal damage (CR 702.7b)");
    }

    [Fact]
    [Validates(Mantle, 1)]
    [Validates(Mantle, 2)]
    public async Task SpiritMantle_CastOnAnOpponentsCreature_BoostsItAndCreaturesCannotTargetIt()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Carol!, "Grizzly Bears");
        var other = On(game, game.Bob, "Grizzly Bears");
        var fanatic = On(game, game.Bob, "Mogg Fanatic");
        var ping = fanatic.Abilities.OfType<ActivatedAbility>().Single();

        var aura = await Cast(game, Mantle, bears);

        AssertEnchanted(Mantle, bears);
        AssertPrinted(Mantle, other);
        aura.Abilities.OfType<ProtectionAbility>().Should().BeEmpty("the creature has protection, not the Aura");
        Protection.IsProtectedFrom(aura, other).Should().BeFalse();
        var targets = ping.TargetRequests.Single().CandidatesIn(game.Context(game.Bob), fanatic);
        targets.Should().Contain(other).And.NotContain(bears, "a creature's ability cannot target it (CR 702.16b)");
    }

    [Fact]
    public async Task SpiritMantle_PreventsDamageFromABlockedCreature()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Mantle], Battlefield: ["Hill Giant", "Plains", "Plains"]),
            new(Battlefield: ["Grizzly Bears"]), new());
        var aura = table.In(table.Alice, ZoneType.Hand, Mantle);
        var giant = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(giant.InstanceId);
        table.Blocks.Add((bears.InstanceId, giant.InstanceId));

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));

        table.Problems.Should().BeEmpty();
        giant.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield, "damage from a creature is prevented (CR 702.16e)");
    }

    [Fact]
    public async Task SpiritMantle_TheEnchantedAttackerCannotBeBlockedByACreature()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Mantle], Battlefield: ["Grizzly Bears", "Plains", "Plains"]),
            new(Battlefield: ["Hill Giant"]), new());
        var aura = table.In(table.Alice, ZoneType.Hand, Mantle);
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var giant = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(bears.InstanceId);
        table.Blocks.Add((giant.InstanceId, bears.InstanceId));

        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)));

        bears.Zone.Should().Be(ZoneType.Battlefield);
        table.Bob.LifeTotal.Should().Be(17, "the attack got through (CR 702.16e)");
    }

    [Fact]
    [Validates(Touch, 1)]
    [Validates(Touch, 2)]
    public async Task TezzeretsTouch_MakesOnlyTheEnchantedArtifactAFiveFiveCreature()
    {
        using var game = ThreeSeats();
        On(game, game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Touch, ZoneType.Hand);
        game.AddMana(game.Alice, "UUBB");

        (await game.CastAsync(game.Alice, aura)).Should().BeFalse("enchant artifact");
        var stone = On(game, game.Carol!, "Mind Stone");
        var other = On(game, game.Bob, "Mind Stone");
        (await game.CastAsync(game.Alice, aura, stone)).Should().BeTrue();
        await game.ResolveAsync();

        AssertEnchanted(Touch, stone);
        CurrentCharacteristics.HasType(stone, CardType.Artifact).Should().BeTrue("in addition to its other types (CR 205.1b)");
        other.IsEffectivelyCreature().Should().BeFalse();
        game.Leave(aura, ZoneType.Exile);
        stone.IsEffectivelyCreature().Should().BeFalse();
    }

    [Fact]
    [Validates(Touch, 3)]
    public async Task TezzeretsTouch_TheEnchantedArtifactDies_ItReturnsToItsOwnersHand()
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, Touch);
        var aura = await Cast(game, Touch, host);
        AssertEnchanted(Touch, host);

        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(host);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(aura);
    }

    [Fact]
    public async Task TezzeretsTouch_TheCardLeftTheGraveyardFirst_NothingReturns()
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, Touch);
        await Cast(game, Touch, host);

        game.Leave(host, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(host, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();

        host.Zone.Should().Be(ZoneType.Exile, "a card that left the graveyard is a new object (CR 400.7)");
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    [Validates(Animate, 1)]
    [Validates(Animate, 2)]
    [Validates(Animate, 3)]
    public async Task AnimateDead_ReturnsAnOpponentsCreatureCard_AndItsControllerSacrificesItWhenTheAuraLeaves()
    {
        using var game = ThreeSeats();
        game.Place(game.Carol!, "Lightning Bolt", ZoneType.Graveyard);
        var living = On(game, game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Animate, ZoneType.Hand);
        game.AddMana(game.Alice, "BB");

        (await game.CastAsync(game.Alice, aura)).Should().BeFalse("enchant creature card in a graveyard");
        var dead = Buried(game, game.Carol!);
        (await game.CastAsync(game.Alice, aura, dead)).Should().BeTrue();
        await game.ResolveAsync();

        dead.Zone.Should().Be(ZoneType.Battlefield);
        dead.Controller.Should().BeSameAs(game.Alice);
        aura.AttachedTo.Should().BeSameAs(dead);
        AssertEnchanted(Animate, dead);
        AssertPrinted(Animate, living);

        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.Leave(aura, ZoneType.Graveyard);
        await game.ResolveAsync();

        sacrificed.Should().ContainSingle(e => e.SacrificedCard == dead).Which.SacrificingPlayer.Should().BeSameAs(game.Alice);
        game.Carol!.Zones.Graveyard.GetCards().Should().Contain(dead, "its owner's graveyard");
    }

    // B6 — CR 303.4c, 704.5m, 702.16c: it is returned, the Aura cannot enchant it, the Aura goes and it is sacrificed.
    [Fact]
    public async Task AnimateDead_OnACreatureItCannotEnchant_ReturnsItThenSacrificesIt()
    {
        using var game = ThreeSeats();
        var knight = Buried(game, game.Bob, "White Knight");
        var moves = game.Record<CardMovedEvent>();
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var aura = (Permanent)game.Place(game.Alice, Animate, ZoneType.Hand);
        game.AddMana(game.Alice, "BB");

        (await game.CastAsync(game.Alice, aura, knight)).Should().BeTrue("protection does not work from the graveyard");
        await game.ResolveAsync();

        moves.Should().Contain(m => m.Card == knight && m.ToZone == ZoneType.Battlefield);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        knight.Zone.Should().Be(ZoneType.Graveyard);
        sacrificed.Should().ContainSingle(e => e.SacrificedCard == knight);
    }

    // B7 — CR 400.7.
    [Fact]
    public async Task AnimateDead_TheCardLeavesTheGraveyardBeforeItsTriggerResolves_NothingReturns()
    {
        using var game = ThreeSeats();
        var dead = Buried(game, game.Bob);
        var moves = game.Record<CardMovedEvent>();
        var aura = (Permanent)game.Enter(game.Alice, Animate);
        aura.AttachedTo.Should().BeSameAs(dead);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(dead, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();

        dead.Zone.Should().Be(ZoneType.Exile);
        moves.Should().NotContain(m => m.Card == dead && m.ToZone == ZoneType.Battlefield);
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 303.4c, 704.5m — as its trigger resolves the Aura loses "enchant creature card in a graveyard", also when
    // the card cannot be returned: it is then on an object it cannot enchant.
    [Fact]
    public async Task AnimateDead_TheCardCannotEnterTheBattlefield_TheAuraGoesToTheGraveyard()
    {
        using var game = ThreeSeats();
        game.Enter(game.Carol!, "Grafdigger's Cage");
        var dead = Buried(game, game.Bob);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var aura = (Permanent)game.Place(game.Alice, Animate, ZoneType.Hand);
        game.AddMana(game.Alice, "BB");

        (await game.CastAsync(game.Alice, aura, dead)).Should().BeTrue();
        await game.ResolveAsync();

        dead.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        sacrificed.Should().BeEmpty();
    }

    // B8 — CR 603.6a.
    [Fact]
    public async Task AnimateDead_TheReturnedCreaturesEntersTrigger_FiresOnce()
    {
        using var game = ThreeSeats();
        var visionary = Buried(game, game.Bob, "Elvish Visionary");
        var drawn = game.Record<CardDrawnEvent>();

        await Cast(game, Animate, visionary);

        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task AllFourAreOfferedInAThreeSeatGame()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Cartouche, Mantle, Touch, Animate],
                Battlefield: ["Tundra", "Underground Sea", "Scrubland", "Grizzly Bears"]),
            new(Battlefield: ["Ornithopter"], Graveyard: ["Hill Giant"]), new());
        var hand = table.Alice.Zones.Hand.GetCards().ToList();
        List<Guid>? offered = null;

        await table.RunAsync(p =>
        {
            if (table.AliceTurn && table.IsMain && p.LegalActions is { } actions)
                offered ??= [.. actions.CastableCardIds];
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        offered.Should().NotBeNull().And.Contain(hand.Select(c => c.InstanceId));
    }

    // ---- X2: the Aura leaves and is cast again (CR 400.7) ----

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    public async Task TheAuraBounced_ItsEffectEnds_AndCastAgainItAffectsOnlyTheSecondPermanent(string name)
    {
        using var game = ThreeSeats();
        var first = Host(game, HostSeat(game, name), name);
        var second = Host(game, SecondSeat(game, name), name);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, first);

        game.Leave(aura, ZoneType.Hand);
        AssertPrinted(name, first);
        game.Services.Effects.EffectCount.Should().Be(effects);

        game.AddMana(game.Alice, "WWUUBB");
        (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(name, second);
        AssertPrinted(name, first);
    }

    [Fact]
    public async Task AnimateDeadBounced_TheCreatureIsSacrificed_AndCastAgainItAffectsOnlyTheSecondCreature()
    {
        using var game = ThreeSeats();
        var first = Buried(game, game.Bob);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, Animate, first);

        game.Leave(aura, ZoneType.Hand);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Effects.EffectCount.Should().Be(effects);

        var second = Buried(game, game.Carol!);
        game.AddMana(game.Alice, "BB");
        (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
        await game.ResolveAsync();

        second.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Graveyard);
        aura.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(Animate, second);
    }

    // ---- X3: the enchanted permanent leaves and returns (CR 400.7) ----

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    [InlineData(Animate)]
    public async Task TheEnchantedPermanentLeavesAndReturns_TheAuraDiesAndTheNewObjectIsNotAffected(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, HostSeat(game, name), name);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, host);
        AssertEnchanted(name, host);
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        game.Leave(host, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        host.Zone.Should().Be(ZoneType.Battlefield, "Animate Dead's sacrifice names the creature it returned, not this object");
        sacrificed.Should().BeEmpty();
        AssertPrinted(name, host);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    // ---- X4: no longer a legal object (CR 704.5m) ----

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    public async Task OnAnAnimatedLandThatStopsBeingACreature_FallsOff(string name)
    {
        using var game = ThreeSeats();
        var seat = HostSeat(game, name);
        var vault = On(game, seat, "Mutavault");
        var animate = vault.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
        game.AddMana(seat, "1");
        (await game.ActivateAsync(seat, animate)).Should().BeTrue();
        await game.ResolveAsync();
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, name, vault);
        vault.GetEffectivePower().Should().Be(3);

        await game.RunTurnAsync(game.Alice, turn: 1); // the animation ends at cleanup (CR 514.2)
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        vault.IsEffectivelyCreature().Should().BeFalse();
        game.Services.Effects.EffectCount.Should().BeLessThanOrEqualTo(effects);
    }

    private static DefinedStaticEffect Without(CardType type, Permanent from) => new(
        ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(type)),
            new LayerPart.Type(TypeChange.Remove(types: [type]))),
        Layer.Type, from);

    [Theory]
    [InlineData(Touch, CardType.Artifact)]
    [InlineData(Animate, CardType.Creature)]
    public async Task ThePermanentStopsBeingWhatTheAuraEnchants_TheAuraFallsOff(string name, CardType taken)
    {
        using var game = ThreeSeats();
        var host = name == Touch ? On(game, game.Bob, "Mind Stone") : Buried(game, game.Bob);
        var other = On(game, game.Carol!, "Forest");
        var aura = await Cast(game, name, host);
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        // Arranged: an effect of another permanent that takes the type away.
        game.Services.Effects.Register(Without(taken, other));
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        if (name == Animate)
        {
            sacrificed.Should().ContainSingle().Which.SacrificedCard.Should().BeSameAs(host, "the Aura left the battlefield");
            host.Zone.Should().Be(ZoneType.Graveyard);
        }
        else
        {
            sacrificed.Should().BeEmpty();
            host.IsEffectivelyCreature().Should().BeFalse();
        }
    }

    // ---- X5, X6: control changes (CR 109.5) ----

    [Theory]
    [InlineData(Mantle, false)]
    [InlineData(Touch, false)]
    [InlineData(Animate, false)]
    [InlineData(Mantle, true)]
    [InlineData(Touch, true)]
    [InlineData(Animate, true)]
    public async Task AControlChange_OfThePermanentOrOfTheAura_LeavesTheStaticEffect(string name, bool stealAura)
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, name);
        var aura = await Cast(game, name, host);
        var registered = game.Services.Effects.EffectCount;

        (stealAura ? aura : host).ChangeController(game.Carol!);
        game.CheckStateBasedActions();

        aura.AttachedTo.Should().BeSameAs(host);
        AssertEnchanted(name, host);
        game.Services.Effects.EffectCount.Should().Be(registered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cartouche_WhenAnotherPlayerGainsControlOfTheCreatureOrTheAura_FallsOffAndItsEffectEnds(bool stealAura)
    {
        using var game = ThreeSeats();
        var host = On(game, game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, Cartouche, host);

        (stealAura ? aura : host).ChangeController(game.Carol!);
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        AssertPrinted(Cartouche, host);
        game.Services.Effects.EffectCount.Should().Be(effects);
    }

    [Fact]
    public async Task AnimateDead_AnotherPlayerGainsControlOfTheCreature_ThatPlayerSacrificesIt()
    {
        using var game = ThreeSeats();
        var dead = Buried(game, game.Bob);
        var aura = await Cast(game, Animate, dead);
        dead.ChangeController(game.Carol!);
        game.CheckStateBasedActions();
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        game.Leave(aura, ZoneType.Graveyard);
        await game.ResolveAsync();

        sacrificed.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(game.Carol);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(dead);
    }

    [Fact]
    public async Task TezzeretsTouch_AfterTheAuraChangesController_TheCardStillReturnsToItsOwnersHand()
    {
        using var game = ThreeSeats();
        var host = Host(game, game.Bob, Touch);
        var aura = await Cast(game, Touch, host);
        aura.ChangeController(game.Carol!);
        game.CheckStateBasedActions();

        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(host);
    }

    // ---- B2: the token trigger with the Aura gone or stolen (CR 603.3a, 608.2h) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cartouche_TheTokenOnTheStack_IsItsTriggersControllers(bool auraStolen)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Cartouche], Battlefield: ["Grizzly Bears", "Plains"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Cartouche);
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        var cast = false;
        var acted = false;

        await table.RunAsync(_ =>
        {
            if (!table.AliceTurn || !table.IsMain) return null;
            if (!cast && table.StackCount == 0) { cast = true; return LiveTable.Cast(aura); }
            if (!acted && aura.Zone == ZoneType.Battlefield && table.StackCount == 1)
            {
                using var scope = table.Facade.Game.EnterScope();
                if (auraStolen) aura.ChangeController(table.Bob);
                else table.Facade.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
                acted = true;
            }
            return null;
        }, _ => null);

        table.Problems.Should().BeEmpty();
        acted.Should().BeTrue();
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken);
        table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().NotContain(p => p.IsToken);
    }

    // ---- X7, X8: copies (CR 707) ----

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    [InlineData(Animate)]
    public async Task ATokenCopyOfTheEnchantedPermanent_HasNoneOfTheAurasEffects(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, HostSeat(game, name), name);
        var aura = await Cast(game, name, host);

        var token = await CopyToken(game, host);

        AssertPrinted(name, token);
        AssertEnchanted(name, host);
        game.Leave(aura, ZoneType.Exile);
        await game.ResolveAsync();
        token.Zone.Should().Be(ZoneType.Battlefield, "Animate Dead's sacrifice names the creature it returned");
    }

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    [InlineData(Animate)]
    public async Task ATokenCopyOfTheAura_HasItsOwnEffect_AndKeepsItWhenTheOriginalLeaves(string name)
    {
        using var game = ThreeSeats();
        var first = Host(game, HostSeat(game, name), name);
        var original = await Cast(game, name, first);
        var second = Host(game, SecondSeat(game, name), name);
        game.Script(game.Alice).QueueFromPile(second);

        var copy = await CopyToken(game, original);
        await game.ResolveAsync();

        copy.AttachedTo.Should().BeSameAs(second);
        second.Zone.Should().Be(ZoneType.Battlefield);
        AssertEnchanted(name, first);
        AssertEnchanted(name, second);
        game.Leave(original, ZoneType.Exile);
        await game.ResolveAsync();
        AssertEnchanted(name, second);
        if (name == Animate) first.Zone.Should().Be(ZoneType.Graveyard);
        else AssertPrinted(name, first);
    }

    // CR 707.2 — a permanent that enters as a copy of the Aura has its own static effect, made by the copy path
    // rather than by building the card.
    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    [InlineData(Animate)]
    public async Task CopyEnchantmentAsACopyOfTheAura_HasItsOwnEffect_AndLosesItWhenItLeaves(string name)
    {
        using var game = ThreeSeats();
        var first = Host(game, HostSeat(game, name), name);
        var original = await Cast(game, name, first);
        var second = Host(game, SecondSeat(game, name), name);
        var effects = game.Services.Effects.EffectCount;
        var copier = (Permanent)game.Place(game.Alice, "Copy Enchantment", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueFromPile(second);
        game.AddMana(game.Alice, "2U");

        (await game.CastAsync(game.Alice, copier)).Should().BeTrue();
        await game.ResolveAsync();

        copier.AttachedTo.Should().BeSameAs(second);
        AssertEnchanted(name, first);
        AssertEnchanted(name, second);
        game.Leave(copier, ZoneType.Exile);
        await game.ResolveAsync();
        game.Services.Effects.EffectCount.Should().Be(effects);
        AssertEnchanted(name, first);
        if (name == Animate) second.Zone.Should().Be(ZoneType.Graveyard);
        else AssertPrinted(name, second);
    }

    // ---- X9: a fork of the game ----

    [Theory]
    [InlineData(Cartouche)]
    [InlineData(Mantle)]
    [InlineData(Touch)]
    [InlineData(Animate)]
    public async Task InAFork_TheEffectFollowsTheForksAura(string name)
    {
        using var game = ThreeSeats();
        var host = Host(game, HostSeat(game, name), name);
        var aura = await Cast(game, name, host);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkHost = (Permanent)fork.CardMap[host.InstanceId];
        using (forkGame.EnterScope())
        {
            AssertEnchanted(name, forkHost);
            forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
            AssertPrinted(name, forkHost);
        }
        AssertEnchanted(name, host);
        aura.AttachedTo.Should().BeSameAs(host);
    }

    // ---- X10: a player leaves (CR 800.4a) ----

    [Theory]
    [InlineData(Cartouche, false)]
    [InlineData(Mantle, false)]
    [InlineData(Touch, false)]
    [InlineData(Animate, false)]
    [InlineData(Mantle, true)]
    [InlineData(Touch, true)]
    [InlineData(Animate, true)]
    public async Task APlayerConcedesAtThreeSeats_TheAuraAndItsEffectAreGone(string name, bool hostOwnerLeaves)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Tundra", "Underground Sea", "Scrubland", "Grizzly Bears"]),
            new(Battlefield: ["Grizzly Bears", "Ornithopter"], Graveyard: ["Grizzly Bears"]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, name);
        var host = (Permanent)(name switch
        {
            Cartouche => table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears"),
            Mantle => table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears"),
            Touch => table.In(table.Bob, ZoneType.Battlefield, "Ornithopter"),
            _ => table.In(table.Bob, ZoneType.Graveyard, "Grizzly Bears"),
        });
        table.PreferTargets.Add(host.InstanceId);
        var before = table.Facade.ContinuousEffects.EffectCount;
        var cast = false;
        var conceded = false;
        int? effectsAttached = null;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.IsMain || table.StackCount != 0) return null;
            if (!cast && table.AliceTurn) { cast = true; return LiveTable.Cast(aura); }
            if (aura.AttachedTo == host && host.Zone == ZoneType.Battlefield)
            {
                effectsAttached = table.Facade.ContinuousEffects.EffectCount;
                conceded = true;
                _ = table.Facade.ConcedeAsync(hostOwnerLeaves ? table.Bob.Id : table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 2);

        // The departure retires the open priority prompt, so the harness's pass to it is refused (CR 800.4).
        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        effectsAttached.Should().BeGreaterThan(before);
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before);
        if (hostOwnerLeaves)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            table.Alice.Zones.Graveyard.GetCards().Should().Contain(aura);
        }
        else
        {
            table.Alice.Zones.Battlefield.GetCards().Should().NotContain(aura);
            using var scope = table.Facade.Game.EnterScope();
            if (host.Zone == ZoneType.Battlefield) AssertPrinted(name, host);
        }
    }

    // ---- X11: one board wipe ----

    [Fact]
    public async Task ABoardWipeOfTheHosts_PutsEveryAuraInTheGraveyardAndLeavesNoEffect()
    {
        using var game = ThreeSeats();
        var mine = On(game, game.Alice, "Grizzly Bears");
        var bears = On(game, game.Bob, "Grizzly Bears");
        var thopter = Host(game, game.Carol!, Touch);
        var dead = Buried(game, game.Bob);
        var effects = game.Services.Effects.EffectCount;
        var triggers = game.Services.Triggers.RegisteredCount;
        var auras = new[]
        {
            await Cast(game, Cartouche, mine), await Cast(game, Mantle, bears),
            await Cast(game, Touch, thopter), await Cast(game, Animate, dead),
        };
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        var moves = game.Record<CardMovedEvent>();

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            foreach (var host in new[] { mine, bears, thopter, dead })
                game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        foreach (var aura in auras)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            moves.Should().ContainSingle(m => m.Card == aura);
        }
        moves.Should().ContainSingle(m => m.Card == thopter && m.ToZone == ZoneType.Hand, "Tezzeret's Touch returns it once");
        token.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.EffectCount.Should().Be(effects);
        game.Services.Triggers.RegisteredCount.Should().Be(triggers);
    }

    // ---- performance bound: registrations grow linearly ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RegistrationsScaleWithTheNumberOfAuras(int copies)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var auras = Enumerable.Range(0, copies).SelectMany(_ => new[] { Cartouche, Mantle, Touch, Animate })
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var services = game.Services;
        var effects = services.Effects.EffectCount;
        var handlers = ((EventBus)services.EventBus).HandlerCount;

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        services.Effects.EffectCount.Should().Be(effects + 4 * copies, "each Aura registers one effect, including Tezzeret's Touch (CR 613.6)");

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Exile);
        services.Effects.EffectCount.Should().Be(effects);
        ((EventBus)services.EventBus).HandlerCount.Should().Be(handlers);
    }
}
