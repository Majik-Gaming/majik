using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "R")]
public class FuryFactoryTests
{
    [Fact]
    public void FuryHasThePrintedShapeAndTwoTriggers()
    {
        var fury = NamedCardFactory.Create("Fury", new Player("Alice", 20)).Should().BeAssignableTo<Creature>().Which;
        fury.Name.Should().Be("Fury");
        fury.BasePower.Should().Be(3);
        fury.BaseToughness.Should().Be(3);
        fury.HasType(CardType.Creature).Should().BeTrue();
        fury.HasSubtype(CardSubtype.Elemental).Should().BeTrue();
        fury.HasSubtype(CardSubtype.Incarnation).Should().BeTrue();
        fury.Abilities.OfType<KeywordAbility>().Select(keyword => keyword.Keyword)
            .Should().Contain(new[] { "Double strike", "Evoke" });
        var triggers = fury.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(2);
        var damage = triggers.Single(trigger => trigger.TargetRequests.Count > 0);
        damage.DamageDivision!.TotalDamage.Should().Be(4);
        damage.TargetRequests[0].Description.Should().Contain("creatures and/or planeswalkers");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task SlotsAreOptionalAndTheDamageKeepsItsAnnouncedPosition(bool fourSeats, int recipients)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var targets = new[]
        {
            (Permanent)game.Place(game.Alice, "Wall of Stone"),
            (Permanent)game.Place(game.Bob, "Wall of Stone"),
            (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated"),
            (Permanent)game.Place(game.Bob, "Colossal Dreadmaw"),
        };
        var spare = game.Place(game.Bob, "Grizzly Bears");
        var loyalty = targets[2].GetEffectiveLoyalty();
        var agent = game.Script(game.Alice);
        agent.QueueTargets(targets.Take(recipients).ToArray());
        if (recipients > 1)
            agent.QueueDamageDivision([1, .. Enumerable.Repeat(1, recipients - 2), 5 - recipients]);

        var fury = game.Place(game.Alice, "Fury", ZoneType.Hand);
        game.AddMana(game.Alice, "CCCR");
        (await game.CastAsync(game.Alice, fury)).Should().BeFalse("the printed mana cost includes a second red mana");
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, fury)).Should().BeTrue();
        await game.ResolveAsync();

        var request = agent.TargetRequestsSeen.Should().ContainSingle().Which;
        request.MinTargets.Should().Be(0);
        request.MaxTargets.Should().Be(4);
        request.LegalCandidates.Should().Contain(spare).And.Contain(targets[0]).And.Contain(targets[2]);
        request.LegalCandidates.Should().NotContain(game.Bob);
        targets[0].MarkedDamage.Should().Be(recipients switch { 0 => 0, 1 => 4, _ => 1 });
        targets[1].MarkedDamage.Should().Be(recipients switch { 2 => 3, >= 3 => 1, _ => 0 });
        targets[2].GetEffectiveLoyalty().Should().Be(loyalty - (recipients switch { 3 => 2, 4 => 1, _ => 0 }));
        targets[3].MarkedDamage.Should().Be(recipients == 4 ? 1 : 0);
        fury.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)fury).EvokeWasPaid.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EvokeAndDamageResolveInEitherOrder(bool sacrificeFirst)
    {
        using var game = new TestGame();
        var fury = game.Place(game.Alice, "Fury", ZoneType.Hand);
        var pitch = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var first = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var second = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var agent = game.Script(game.Alice);
        agent.QueueTriggerOrder(triggers => (sacrificeFirst
            ? triggers.OrderByDescending(trigger => trigger is TriggeredAbility { TargetRequests.Count: > 0 })
            : triggers.OrderBy(trigger => trigger is TriggeredAbility { TargetRequests.Count: > 0 })).ToArray());
        agent.QueueTargets([first, second]);
        agent.QueueDamageDivision(1, 3);

        var cost = CastOptions.Candidates(game.Alice, game.Context()).Single(offer =>
            offer.Card == fury && offer.Kind == CastOptions.EvokeKind).Alternative;
        cost.Should().NotBeNull();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(fury, [], AlternativeCost: cost))).Should().BeTrue();
        pitch.Zone.Should().Be(ZoneType.Exile);
        var onBattlefieldDuringDamage = new List<bool>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit =>
        {
            if (hit.SourceCard == fury) onBattlefieldDuringDamage.Add(fury.IsPresentOnBattlefield);
        });
        await game.ResolveAsync();

        onBattlefieldDuringDamage.Should().Equal(!sacrificeFirst, !sacrificeFirst);
        fury.Zone.Should().Be(ZoneType.Graveyard);
        first.MarkedDamage.Should().Be(1);
        second.MarkedDamage.Should().Be(3);
    }

    [Fact]
    public async Task TheDefaultAnnouncementSplitsDamageEvenly()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var second = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Script(game.Alice).QueueTargets([first, second]);
        await game.EnterAsync(game.Alice, "Fury");
        await game.ResolveAsync();

        first.MarkedDamage.Should().Be(2);
        second.MarkedDamage.Should().Be(2);
    }

    [Fact]
    public async Task TheWholeDivisionCanRemoveFourLoyaltyFromOnePlaneswalker()
    {
        using var game = new TestGame();
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var loyalty = walker.GetEffectiveLoyalty();
        game.Script(game.Alice).QueueTargets([walker]);
        await game.EnterAsync(game.Alice, "Fury");
        await game.ResolveAsync();

        walker.GetEffectiveLoyalty().Should().Be(loyalty - 4);
        walker.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task ABackFacePlaneswalkerLosesLoyaltyRatherThanTakingMarkedDamage()
    {
        using var game = new TestGame();
        var ral = (Permanent)game.Place(game.Bob, "Ral, Monsoon Mage");
        var wall = (Permanent)game.Place(game.Alice, "Wall of Stone");
        using (game.Game.EnterScope())
        {
            ral.MdfcState!.Transform();
            CountersService.Add(ral, CounterType.Loyalty, 2, replacements: null);
        }
        ral.IsEffectivePlaneswalker().Should().BeTrue();

        game.Script(game.Alice).QueueTargets([ral, wall]);
        game.Script(game.Alice).QueueDamageDivision(1, 3);
        await game.EnterAsync(game.Alice, "Fury");
        await game.ResolveAsync();

        ral.GetEffectiveLoyalty().Should().Be(1);
        ral.MarkedDamage.Should().Be(0);
        wall.MarkedDamage.Should().Be(3);
    }
}
