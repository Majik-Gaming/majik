using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

public class KalitasTraitorOfGhetTests
{
    private readonly Player _alice = new("Alice", 20);
    private static void PlaceKalitasOnBattlefield(Player controller, Creature kalitas)
    {
        controller.Zones.Battlefield.AddCard(kalitas);
        kalitas.SetZone(ZoneType.Battlefield);
    }

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Kalitas_Identity_LegendaryVampireKnight_3_4_AtCost2BB()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);

        k.Name.Should().Be("Kalitas, Traitor of Ghet");
        k.ManaCost.Should().Be("{2}{B}{B}");
        k.HasType(CardType.Creature).Should().BeTrue();
        k.Supertypes.Should().Contain(CardSupertype.Legendary);
        k.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        k.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
        k.BasePower.Should().Be(3);
        k.BaseToughness.Should().Be(4);
        k.Owner.Should().BeSameAs(_alice);
        k.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Kalitas_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Kalitas, Traitor of Ghet", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Kalitas, Traitor of Ghet");
        c.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
    }

    [Fact]
    public void Kalitas_HasLifelinkMarker()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);

        k.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(a => a.Keyword == "Lifelink",
                "Kalitas's printed text leads with Lifelink (CR 702.15)");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Murder", true)]
    [InlineData("Lightning Bolt", true)]
    public async Task OpposingBear_OnlyDiesAndTriggersTheWatcherWithoutKalitas(string? removal, bool replace)
    {
        using var game = new TestGame();
        if (replace) game.Place(game.Alice, KalitasTraitorOfGhetFactory.CardName);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var island = game.Place(game.Bob, "Island", ZoneType.Library);
        var watcher = game.Place(game.Bob, new Creature("Watcher", "", 1, 4));
        var draws = new TriggeredAbility(watcher, game.Bob, Triggers.OnDies(bear), effects:
            [new Effect("Draw a card", () => { Fx.DrawCardsForTests(game.Bob, 1); })],
            activeZones: [ZoneType.Battlefield]);
        watcher.AddAbility(draws);
        game.Services.Triggers.RegisterTriggeredAbility(draws);

        var moves = game.Record<CardMovedEvent>();
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        var intervals = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, bear)) intervals.Add("Bear");
            if (IsZombie(move.Card)) intervals.Add("Zombie Token");
        });
        game.Services.EventBus.Subscribe<PriorityReceivedEvent>(_ => intervals.Add("priority"));

        await CastAsync(game, game.Alice, removal ?? "Murder", removal == "Lightning Bolt" ? "R" : "1BB", bear);

        var departure = moves.Should().ContainSingle(move => ReferenceEquals(move.Card, bear)).Subject;
        departure.FromZone.Should().Be(ZoneType.Battlefield);
        departure.ToZone.Should().Be(replace ? ZoneType.Exile : ZoneType.Graveyard);
        if (!replace)
        {
            triggers.Should().ContainSingle(trigger => ReferenceEquals(trigger.Ability, draws));
            island.Zone.Should().Be(ZoneType.Hand);
            Zombies(game.Alice).Should().BeEmpty();
            return;
        }

        triggers.Should().BeEmpty();
        island.Zone.Should().Be(ZoneType.Library);
        var zombie = Zombies(game.Alice).Should().ContainSingle().Subject;
        zombie.Owner.Should().BeSameAs(game.Alice);
        zombie.Controller.Should().BeSameAs(game.Alice);
        zombie.BasePower.Should().Be(2);
        zombie.BaseToughness.Should().Be(2);
        CardColors.GetColors(zombie).Should().Equal(ManaColor.Black);
        var arrival = moves.Should().ContainSingle(move => ReferenceEquals(move.Card, zombie)).Subject;
        arrival.Simultaneous.Should().BeSameAs(departure.Simultaneous).And.NotBeNull();
        var firstMove = Math.Min(intervals.IndexOf("Bear"), intervals.IndexOf("Zombie Token"));
        var lastMove = Math.Max(intervals.IndexOf("Bear"), intervals.IndexOf("Zombie Token"));
        intervals.Skip(firstMove).Take(lastMove - firstMove + 1).Should().NotContain("priority");
    }

    [Fact]
    public async Task SacrificedCreature_GoesToExileAndStillAnnouncesTheSacrifice()
    {
        using var game = new TestGame();
        game.Place(game.Alice, KalitasTraitorOfGhetFactory.CardName);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        game.SetTurn(game.Bob);
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.Place(game.Bob, "Forest", ZoneType.Library);
        await CastAsync(game, game.Bob, "Village Rites", "B");

        var sacrifice = sacrifices.Should().ContainSingle().Subject;
        sacrifice.SacrificedCard.Should().BeSameAs(bear);
        sacrifice.SacrificingPlayer.Should().BeSameAs(game.Bob);
        sacrifice.Cause.IsCost.Should().BeTrue();
        sacrifice.Move!.ToZone.Should().Be(ZoneType.Exile);
        bear.Zone.Should().Be(ZoneType.Exile);
        Zombies(game.Alice).Should().ContainSingle();
    }

    [Theory]
    [InlineData("Murder", "1BB")]
    [InlineData("Lightning Bolt", "R")]
    public async Task PreventedTokenCreation_StillExilesTheCreature(string removal, string mana)
    {
        using var game = new TestGame();
        game.Place(game.Alice, KalitasTraitorOfGhetFactory.CardName);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            static (_, _) => true, static (_, _) => null));

        await CastAsync(game, game.Alice, removal, mana, bear);

        bear.Zone.Should().Be(ZoneType.Exile);
        Zombies(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task CurrentControllers_DetermineEligibilityAndWhoCreatesTheToken()
    {
        using var game = new TestGame();
        var kalitas = (Permanent)game.Place(game.Alice, KalitasTraitorOfGhetFactory.CardName);
        var ownedByAlice = game.Place(game.Alice, "Grizzly Bears");
        var ownedByBob = game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(kalitas, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)ownedByAlice, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)ownedByBob, game.Alice));

        await CastAsync(game, game.Alice, "Murder", "1BB", ownedByAlice);
        await CastAsync(game, game.Alice, "Murder", "1BB", ownedByBob);

        ownedByAlice.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Exile.GetCards().Should().Contain(ownedByBob);
        Zombies(game.Alice).Should().BeEmpty();
        Zombies(game.Bob).Should().ContainSingle();
    }

    [Theory]
    [InlineData("own creature", ZoneType.Graveyard)]
    [InlineData("opponent token", ZoneType.Graveyard)]
    [InlineData("noncreature", ZoneType.Graveyard)]
    [InlineData("bounce", ZoneType.Hand)]
    [InlineData("discard", ZoneType.Graveyard)]
    [InlineData("source leaves", ZoneType.Graveyard)]
    public async Task OtherMoves_AreUnaffected(string scenario, ZoneType destination)
    {
        using var game = new TestGame();
        var kalitas = game.Place(game.Alice, KalitasTraitorOfGhetFactory.CardName);
        var player = scenario == "own creature" ? game.Alice : game.Bob;
        var victim = scenario == "opponent token"
            ? game.Place(player, new Creature("Bear token", "", 2, 2) { IsToken = true })
            : game.Place(player, scenario == "noncreature" ? "Sol Ring" : "Grizzly Bears",
                scenario == "discard" ? ZoneType.Hand : ZoneType.Battlefield);

        if (scenario == "source leaves")
            await CastAsync(game, game.Alice, "Boomerang", "UU", kalitas);
        var moves = game.Record<CardMovedEvent>();
        if (scenario == "discard")
        {
            game.PushSpell(game.Alice, new Sorcery("Discard probe", "{0}"),
                new Effect("Discard a card", async ctx => await DiscardChoice.DiscardAsync(ctx, game.Bob, 1)));
            await game.ResolveAsync();
        }
        else
        {
            var (name, mana) = scenario switch
            {
                "bounce" => ("Boomerang", "UU"),
                "noncreature" => ("Shatter", "1R"),
                _ => ("Murder", "1BB"),
            };
            await CastAsync(game, game.Alice, name, mana, victim);
        }

        moves.Should().ContainSingle(move => ReferenceEquals(move.Card, victim) && move.ToZone == destination);
        Zombies(game.Alice).Should().BeEmpty();
    }

    private static async Task CastAsync(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, spell, targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static bool IsZombie(ICard card) => card is Creature { IsToken: true, Name: "Zombie Token" };

    private static IEnumerable<Creature> Zombies(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Creature>().Where(IsZombie);

    [Fact]
    public void PumpAbility_Exists_WithManaAndSacrificeCost()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);

        var pump = k.Abilities.OfType<ActivatedAbility>().Single();
        pump.Costs.OfType<Majik.Core.Costs.ManaCostCost>().Should().ContainSingle(
            "the pump costs {2}{B}");
        pump.Costs.OfType<Majik.Core.Costs.SacrificeFilteredCost>().Should().ContainSingle(
            "the pump sacrifices another Vampire or Zombie");
    }

    [Fact]
    public void PumpAbility_SacrificesVampireOrZombie_AndAddsTwoCounters()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);
        PlaceKalitasOnBattlefield(_alice, k);

        // A Zombie the controller controls, eligible to sacrifice.
        var zombie = new Creature("Walking Corpse", "{1}{B}", 2, 2,
            subtypes: new[] { CardSubtype.Zombie });
        zombie.SetOwner(_alice);
        zombie.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(zombie);
        zombie.SetZone(ZoneType.Battlefield);

        var pump = k.Abilities.OfType<ActivatedAbility>().Single();
        var sacCost = pump.Costs.OfType<Majik.Core.Costs.SacrificeFilteredCost>().Single();

        // Kalitas itself is NOT eligible ("another"); the Zombie is.
        sacCost.CanPay(_alice).Should().BeTrue("the controller has another Zombie to sacrifice");
        sacCost.Pay(_alice);
        _alice.Zones.Battlefield.GetCards().Should().NotContain(zombie,
            "the Zombie was sacrificed");
        _alice.Zones.Battlefield.GetCards().Should().Contain(k,
            "Kalitas itself is not sacrificed ('another')");

        foreach (var effect in pump.Effects) effect.Execute();
        k.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(2,
            "the pump puts two +1/+1 counters on Kalitas");
    }

    [Fact]
    public void PumpAbility_CannotPay_WithNoOtherVampireOrZombie()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);
        PlaceKalitasOnBattlefield(_alice, k);

        var pump = k.Abilities.OfType<ActivatedAbility>().Single();
        var sacCost = pump.Costs.OfType<Majik.Core.Costs.SacrificeFilteredCost>().Single();

        // Only Kalitas (a Vampire) is on the battlefield — but it can't
        // sacrifice ITSELF ("another"), so the cost is unpayable.
        sacCost.CanPay(_alice).Should().BeFalse(
            "Kalitas can't sacrifice itself; no OTHER Vampire/Zombie present");
    }

    // -----------------------------------------------------------------------
    // Re-source-safe (agatha-candidate-gatherer-rebind-bearer-controller) —
    // the pump ability re-homes onto a new bearer via
    // ActivatedAbility.RebindTo (Agatha's Soul Cauldron group-grant; CR 707.2
    // / 613.1f). The "Sacrifice another Vampire or Zombie" cost re-anchors its
    // "another" exclusion to the BEARER (not the original Kalitas), and the
    // effect puts the two +1/+1 counters on the BEARER (ResolutionContext.Source),
    // so a re-sourced copy strengthens the bearer and lets the bearer be
    // sacrificed-around correctly.
    // -----------------------------------------------------------------------

    [Fact]
    public void PumpAbility_IsRebindSafe()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);
        var pump = k.Abilities.OfType<ActivatedAbility>().Single();

        pump.RebindSafe.Should().BeTrue(
            "the pump reads its counter target off ResolutionContext.Source and "
            + "its sacrifice-another cost re-anchors, so Agatha's group-grant may RebindTo it");
    }

    [Fact]
    public void RebindTo_PumpAbility_CountersBearer_AndExcludesBearerFromSacrifice()
    {
        var k = KalitasTraitorOfGhetFactory.Create(_alice);
        PlaceKalitasOnBattlefield(_alice, k);

        // The bearer (a different creature Agatha re-homes the ability to) — a
        // Vampire so it can legally be a sacrifice target for OTHER copies, but
        // the "another" exclusion must exclude IT (not the original Kalitas).
        var bearer = new Creature("Vampire Nighthawk", "{1}{B}{B}", 2, 3,
            subtypes: new[] { CardSubtype.Vampire });
        bearer.SetOwner(_alice);
        bearer.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(bearer);
        bearer.SetZone(ZoneType.Battlefield);

        var pump = k.Abilities.OfType<ActivatedAbility>().Single();
        var rebound = pump.RebindTo(bearer, _alice);

        // The re-homed sacrifice-another cost must exclude the BEARER, not the
        // original Kalitas. With only Kalitas + bearer present (both Vampires),
        // the original Kalitas is now a legal "another" sacrifice for the
        // bearer's rebound ability.
        var sacCost = rebound.Costs.OfType<Majik.Core.Costs.SacrificeFilteredCost>().Single();
        sacCost.EligiblePermanents(_alice).Should().Contain(k,
            "the original Kalitas is 'another' creature relative to the bearer");
        sacCost.EligiblePermanents(_alice).Should().NotContain(bearer,
            "the bearer itself is excluded by 'another' after the re-home");

        sacCost.Pay(_alice);

        // The effect puts the two +1/+1 counters on the BEARER, not the
        // original Kalitas.
        rebound.Resolve();
        bearer.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(2,
            "the rebound pump strengthens the bearer (ResolutionContext.Source)");
        k.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(0,
            "the original Kalitas is untouched by the rebound ability");
    }
}
