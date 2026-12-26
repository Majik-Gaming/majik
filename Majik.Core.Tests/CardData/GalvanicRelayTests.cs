using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Galvanic Relay (Strixhaven: Mystical Archive, {2}{R}, Sorcery).
///
/// Oracle: "Exile the top X cards of your library, where X is the number
/// of times you've cast this spell from your hand this turn. Until the end
/// of your next turn, you may play those cards. Storm (When you cast this
/// spell, copy it for each spell cast before it this turn.)"
///
/// That is not the printed text ("Exile the top card of your library. During
/// your next turn, you may play that card. Storm") and the card is refused
/// (#4408). Storm in a game is proved in <c>BusRowCardsInAGameTests</c>.
/// </summary>
public class GalvanicRelayTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private static void SeedLibrary(Player p, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var c = new Sorcery($"Filler {i}", "{R}");
            c.SetOwner(p);
            c.SetController(p);
            p.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }
    }

    // ---------------------------------------------------------------
    // Identity / dispatch
    // ---------------------------------------------------------------

    [Fact]
    public void Create_HasSorceryShape_2R()
    {
        var g = _game.Place(_alice, "Galvanic Relay", ZoneType.Hand);

        g.Name.Should().Be("Galvanic Relay");
        g.HasType(CardType.Sorcery).Should().BeTrue();
        g.ManaCost.Should().Be("{2}{R}");
        g.ManaCostValue.TotalValue.Should().Be(3);
        CardColors.GetColors(g).Should().Contain(ManaColor.Red);
        g.Owner.Should().BeSameAs(_alice);
        g.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchByName_ReturnsRelayShape()
    {
        var dispatched = NamedCardFactory.Create("Galvanic Relay", _alice);

        dispatched.Should().BeOfType<Sorcery>();
        dispatched.Name.Should().Be("Galvanic Relay");
        dispatched.HasType(CardType.Sorcery).Should().BeTrue();
        dispatched.ManaCost.Should().Be("{2}{R}");
    }

    // ---------------------------------------------------------------
    // Structural shape — Storm trigger attached
    // ---------------------------------------------------------------

    [Fact]
    public void Card_HasStructuralStormTrigger()
    {
        var g = _game.Place(_alice, "Galvanic Relay", ZoneType.Hand);

        var triggers = g.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Galvanic Relay prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(g);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.40a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    // ---------------------------------------------------------------
    // Resolve — exile top X cards using a constant-X tally
    // ---------------------------------------------------------------

    [Fact]
    public void BuildDefinition_ExilesTopXCardsOfControllersLibrary()
    {
        SeedLibrary(_alice, 5);

        var def = GalvanicRelayFactory.BuildDefinition(_alice, getXFn: () => 3);

        def.TargetRequests.Should().BeEmpty();
        def.Modes.Should().BeEmpty();
        def.HasVariableX.Should().BeFalse();

        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _alice.Zones.Exile.GetCards().Should().HaveCount(3,
            "X = 3 → exile the top 3 cards of the controller's library");
        _alice.Zones.Library.GetCards().Should().HaveCount(2,
            "5 - 3 = 2 cards remain in the controller's library");
    }

    [Fact]
    public void BuildDefinition_XZero_ExilesNothing()
    {
        SeedLibrary(_alice, 5);

        var def = GalvanicRelayFactory.BuildDefinition(_alice, getXFn: () => 0);
        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _alice.Zones.Exile.GetCards().Should().BeEmpty(
            "X = 0");
        _alice.Zones.Library.GetCards().Should().HaveCount(5);
    }

    [Fact]
    public void BuildDefinition_XGreaterThanLibrary_ExilesWhatIsAvailable()
    {
        SeedLibrary(_alice, 2);

        var def = GalvanicRelayFactory.BuildDefinition(_alice, getXFn: () => 5);
        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _alice.Zones.Exile.GetCards().Should().HaveCount(2,
            "library only has 2 cards — exile stops short silently per CR 117.x");
        _alice.Zones.Library.GetCards().Should().BeEmpty();
    }
}
