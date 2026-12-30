using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// The cast trigger of Devourer of Destiny as the definition builds it: a self-cast trigger that exiles a target
/// permanent of one or more colors, and rechecks it on resolution (CR 603.2, 608.2b).
/// </summary>
public class DevourerOfDestinyTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Devourer_Identity()
    {
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");

        devourer.Name.Should().Be("Devourer of Destiny");
        devourer.ManaCost.Should().Be("{5}{C}{C}");
        devourer.HasType(CardType.Creature).Should().BeTrue();
        devourer.HasSupertype(CardSupertype.Legendary).Should().BeFalse(
            "Devourer of Destiny is non-Legendary");
        devourer.HasSubtype(CardSubtype.Eldrazi).Should().BeTrue();
        devourer.BasePower.Should().Be(6);
        devourer.BaseToughness.Should().Be(6);
        devourer.Owner.Should().BeSameAs(_alice);
        devourer.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Devourer_IsColorless()
    {
        // CR 105.2a — {C} pips are colorless mana; they don't make the
        // card a color. Devourer's cost is {5}{C}{C} — only generic and
        // colorless pips, no W/U/B/R/G — so the card is colorless.
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");

        CardColors.GetColors(devourer).Should().BeEmpty(
            "{5}{C}{C} has no colored pips — Devourer is colorless");
    }

    [Fact]
    public void Devourer_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Devourer of Destiny", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Devourer of Destiny");
        card.HasSubtype(CardSubtype.Eldrazi).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(6);
        ((Creature)card).BaseToughness.Should().Be(6);
        card.ManaCost.Should().Be("{5}{C}{C}");
    }

    // -----------------------------------------------------------------------
    // Cast trigger — self-cast detection + targeting shape
    // -----------------------------------------------------------------------

    [Fact]
    public void Devourer_CastTrigger_Matches_OnSelfCast()
    {
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");
        var castTrigger = GetCastTrigger(devourer);

        var spell = new StubSpell(devourer, _alice);
        var ev = new SpellCastEvent(spell);

        castTrigger.Condition.Matches(ev, castTrigger).Should().BeTrue();
    }

    [Fact]
    public void Devourer_CastTrigger_DoesNotMatch_OnOtherSpellCast()
    {
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");
        var castTrigger = GetCastTrigger(devourer);

        var other = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        other.SetOwner(_alice);
        var spell = new StubSpell(other, _alice);
        var ev = new SpellCastEvent(spell);

        castTrigger.Condition.Matches(ev, castTrigger).Should().BeFalse();
    }

    [Fact]
    public void Devourer_CastTrigger_RequestsOneTarget_ActiveOnStack()
    {
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");
        var castTrigger = GetCastTrigger(devourer);

        castTrigger.ActiveZones.Should().Contain(ZoneType.Stack);
        castTrigger.TargetRequests.Should().HaveCount(1);
        var req = castTrigger.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Intent.HasAny(BotIntent.Removal).Should().BeTrue();
    }

    [Fact]
    public void Devourer_CastTrigger_CandidateGatherer_OnlyColoredPermanents()
    {
        var devourer = (Creature)_game.Game.CreateCard(_alice, "Devourer of Destiny");
        var castTrigger = GetCastTrigger(devourer);

        // Bob has a colored creature, a colorless artifact, and a colored land.
        var coloredCreature = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        coloredCreature.SetOwner(_bob);
        coloredCreature.SetController(_bob);
        _game.Place(_bob, coloredCreature);

        var colorlessArtifact = new Artifact("Sol Ring", "{1}");
        colorlessArtifact.SetOwner(_bob);
        colorlessArtifact.SetController(_bob);
        _game.Place(_bob, colorlessArtifact);

        var colorlessEldrazi = new Creature("Endless One", "{X}", 0, 0,
            subtypes: new[] { CardSubtype.Eldrazi });
        colorlessEldrazi.SetOwner(_bob);
        colorlessEldrazi.SetController(_bob);
        _game.Place(_bob, colorlessEldrazi);

        // Build a GameContext to drive the gatherer.
        var ctx = new GameContext(
            _alice,
            new[] { _alice, _bob },
            _alice,
            turnNumber: 0,
            currentPhase: StepStateType.PreCombatMain,
            stack: _game.Services.Stack);

        var pool = castTrigger.TargetRequests[0].CandidatesIn(ctx);

        pool.Should().Contain(coloredCreature,
            "Grizzly Bears has {G} — colored");
        pool.Should().NotContain(colorlessArtifact,
            "Sol Ring is colorless — not a legal target");
        pool.Should().NotContain(colorlessEldrazi,
            "colorless Eldrazi are not legal targets for a 'colored permanent' clause");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static TriggeredAbility GetCastTrigger(ICard card) =>
        card.Abilities.OfType<TriggeredAbility>().Single();

    private sealed class StubSpell : ISpell
    {
        public StubSpell(ICard card, Player controller)
        {
            Card = card;
            Controller = controller;
        }

        public ICard Card { get; }
        public Player Controller { get; }
        public Guid Id { get; } = Guid.NewGuid();
        public DateTime Timestamp { get; } = DateTime.UtcNow;
        public bool IsResolving => false;
        public IReadOnlyList<ITarget> Targets { get; } =
            Array.Empty<ITarget>();
        public IReadOnlyList<Majik.Core.Costs.ICost> Costs { get; } =
            Array.Empty<Majik.Core.Costs.ICost>();
        public bool CannotBeCountered => false;
        public ValueTask ResolveAsync(Majik.Core.Players.Agents.IPlayerAgent? agent, Majik.Core.Game.GameContext? game, System.Threading.CancellationToken ct = default) => ValueTask.CompletedTask;
    }
}
