using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for the Lost Caverns of Ixalan explore-token creatures:
/// Cenote Scout ({G} 1/1, ETB explore) and Spyglass Siren ({U} 1/1 Flying, ETB
/// make a Map). CR 701.44 / CR 111.10.
/// </summary>
public class MapTokenCreaturesTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose()
    {
        AgentRegistry.Clear();
        ZoneServiceRegistry.Clear();
    }

    private void ExecuteEtb(Creature card)
    {
        _game.Place(_alice, card);
        ExecuteTrigger(card.Abilities.OfType<TriggeredAbility>().First());
    }

    private static void ExecuteTrigger(TriggeredAbility trigger)
    {
        foreach (var effect in trigger.Effects) effect.Execute();
    }

    // ── Cenote Scout — ETB explore ────────────────────────────────────────

    [Fact]
    public void CenoteScout_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Cenote Scout", _alice);
        c.Name.Should().Be("Cenote Scout");
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.ManaCost.Should().Be("{G}");
        c.HasSubtype(CardSubtype.Merfolk).Should().BeTrue();
        c.HasSubtype(CardSubtype.Scout).Should().BeTrue();
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the ETB explore trigger");
    }

    [Fact]
    public void CenoteScout_Etb_NonLandOnTop_CounterOnSelf()
    {
        var spell = new Creature("Big", "{G}", 3, 3);
        _game.Place(_alice, spell, ZoneType.Library);
        var agent = new ScriptedAgent();
        agent.QueueExploreKeepOnTop(true);
        AgentRegistry.Set(_alice, agent);

        var scout = (Creature)NamedCardFactory.Create("Cenote Scout", _alice);
        ExecuteEtb(scout);

        scout.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "CR 701.44c — the +1/+1 counter lands on the exploring creature (itself)");
    }

    [Fact]
    public void CenoteScout_Etb_LandOnTop_GoesToHand()
    {
        var land = new Land("Forest");
        _game.Place(_alice, land, ZoneType.Library);

        var scout = (Creature)NamedCardFactory.Create("Cenote Scout", _alice);
        ExecuteEtb(scout);

        _alice.Zones.Hand.GetCards().Should().Contain(land);
        scout.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // ── Spyglass Siren — Flying + ETB make a Map ──────────────────────────

    [Fact]
    public void SpyglassSiren_Identity_Flying()
    {
        var c = (Creature)NamedCardFactory.Create("Spyglass Siren", _alice);
        c.Name.Should().Be("Spyglass Siren");
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.ManaCost.Should().Be("{U}");
        c.HasSubtype(CardSubtype.Siren).Should().BeTrue();
        c.HasSubtype(CardSubtype.Pirate).Should().BeTrue();
        CombatAbilities.HasFlying(c).Should().BeTrue("CR 702.9 — Flying");
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the ETB make-a-Map trigger");
    }

    [Fact]
    public async Task SpyglassSiren_Etb_CreatesOneMapToken()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Spyglass Siren");
        await game.ResolveAsync();

        var maps = game.Alice.Zones.Battlefield.GetCards()
            .Where(c => c.Name == "Map Token").ToList();
        maps.Should().ContainSingle("CR 111.10 — one Map token is created on ETB");
        maps[0].HasType(CardType.Artifact).Should().BeTrue();
        maps[0].HasSubtype(CardSubtype.Map).Should().BeTrue();
    }
}
