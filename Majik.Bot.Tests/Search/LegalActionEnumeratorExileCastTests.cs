using FluentAssertions;
using Majik.Bot.Search;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Xunit;
using Majik.Core.Zones;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// Task 2.2 — <see cref="LegalActionEnumerator"/> must enumerate cast-from-
/// exile runtime grants (CR 118.9: madness / Ragavan / foretell / impulse).
/// A card in the player's EXILE zone carrying a
/// <see cref="Card.RuntimeExileCastAllowedCaster"/> grant nominating that
/// player becomes a legal cast when affordable; the enumerator surfaces it as
/// a <see cref="PriorityAction.CastSpell"/> for the engine's exile offer.
/// </summary>
public class LegalActionEnumeratorExileCastTests
{
    [Fact]
    public void ForPriority_SurfacesExileCast_WhenRuntimeGrantNominatesSelf_AndAffordable()
    {
        var s = new BotTestScenario();

        // Exiled, with a cast grant at {R}.
        var temper = (Instant)s.Game.Place(s.Self, "Lightning Bolt", ZoneType.Exile);
        temper.GrantRuntimeExileCast(s.Self, Majik.Core.Costs.PermittedCastPrice.ItsManaCost);

        // One land pays {R}.
        s.AddLandToBattlefield(s.Self, "Mountain");

        var casts = LegalActionEnumerator.ForPriority(s.Context, s.Self)
            .OfType<PriorityAction.CastSpell>()
            .ToList();

        var exileCast = casts.Should().ContainSingle(c => ReferenceEquals(c.Card, temper)).Subject;
        var offer = PriorityLegalActions.Build(s.Context).CastOptions!
            .Should().ContainSingle(o => o.CardInstanceId == temper.InstanceId).Subject;
        exileCast.PermissionOfferId.Should().Be(offer.Id);
        offer.Kind.Should().Be("FromExile");
        offer.Zone.Should().Be("Exile");
        offer.ManaCost.Should().Be("{R}");
    }

    [Fact]
    public void ForPriority_DoesNotSurfaceExileCard_WhenNoRuntimeGrant()
    {
        var s = new BotTestScenario();

        var temper = (Instant)s.Game.Place(s.Self, "Lightning Bolt", ZoneType.Exile);
        // Deliberately NO grant.

        s.AddLandToBattlefield(s.Self, "Mountain");
        s.AddLandToBattlefield(s.Self, "Swamp");

        var casts = LegalActionEnumerator.ForPriority(s.Context, s.Self)
            .OfType<PriorityAction.CastSpell>()
            .ToList();

        casts.Should().NotContain(c => ReferenceEquals(c.Card, temper));
    }

    [Fact]
    public void ForPriority_DoesNotSurfaceExileCard_WhenGrantNominatesOtherPlayer()
    {
        var s = new BotTestScenario();

        var temper = (Instant)s.Game.Place(s.Self, "Lightning Bolt", ZoneType.Exile);
        // Grant is for the opponent, not self.
        temper.GrantRuntimeExileCast(s.Opponent, Majik.Core.Costs.PermittedCastPrice.ItsManaCost);

        s.AddLandToBattlefield(s.Self, "Mountain");
        s.AddLandToBattlefield(s.Self, "Swamp");

        var casts = LegalActionEnumerator.ForPriority(s.Context, s.Self)
            .OfType<PriorityAction.CastSpell>()
            .ToList();

        casts.Should().NotContain(c => ReferenceEquals(c.Card, temper));
    }

    [Fact]
    public void ForPriority_DoesNotSurfaceExileCast_WhenUnaffordable()
    {
        var s = new BotTestScenario();

        var temper = (Instant)s.Game.Place(s.Self, "Lightning Bolt", ZoneType.Exile);
        temper.GrantRuntimeExileCast(s.Self, Majik.Core.Costs.PermittedCastPrice.ItsManaCost);

        // No land, so {R} cannot be paid.
        var casts = LegalActionEnumerator.ForPriority(s.Context, s.Self)
            .OfType<PriorityAction.CastSpell>()
            .ToList();

        casts.Should().NotContain(c => ReferenceEquals(c.Card, temper));
    }
}
