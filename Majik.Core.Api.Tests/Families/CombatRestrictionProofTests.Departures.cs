using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Who the restriction is on once an object has left (CR 400.7, 608.2b, 608.2h).</summary>
public sealed partial class CombatRestrictionProofTests
{
    private static async Task ActivateOn(TestGame game, Permanent source, string mana, params object[] targets)
    {
        var controller = source.Controller!;
        source.ClearSummoningSickness();
        game.AddMana(controller, mana);
        var ability = source.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Label!.Contains(" this turn", StringComparison.Ordinal));
        (await game.ActivateAsync(controller, ability, targets)).Should().BeTrue($"{source.Name} is activated");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ATargetThatLeftIsNotRestrictedEvenIfItReturns(bool returns)
    {
        using var game = Table.New();
        var monitor = (Permanent)game.Place(game.Alice, "Hall Monitor");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ActivateOn(game, monitor, "RC", bears);
        ScenarioKit.Leave(game, bears, ZoneType.Exile);
        if (returns) game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBlock).Should().BeFalse("CR 400.7, 608.2b");
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftDoesNotRestrictTheCardThatReturns(bool returns)
    {
        using var game = Table.New();
        var shark = (Permanent)game.Place(game.Alice, "Tiger Shark, Abyssal Hunter");
        await ActivateOn(game, shark, "UCCCC");
        ScenarioKit.Leave(game, shark, ZoneType.Exile);
        if (returns) game.Services.Zones.MoveCard(shark, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(shark, CombatRestriction.CannotBeBlocked).Should()
            .BeFalse("the card that returned is a new object (CR 400.7)");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AnAuraThatLeftStillNamesTheCreatureItEnchanted()
    {
        using var game = Table.New();
        var manacles = (Permanent)game.Place(game.Alice, "Manacles of Decay");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        manacles.AttachTo(bears);
        await ActivateOn(game, manacles, "R");
        ScenarioKit.Leave(game, manacles, ZoneType.Exile);
        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBlock).Should()
            .BeTrue("CR 608.2h: the source's last-known information says what it enchanted");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacedDepartureRestrictsOnlyTheObjectThatStayed(bool preventsMove)
    {
        using var game = Table.New();
        var monitor = (Permanent)game.Place(game.Alice, "Hall Monitor");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ActivateOn(game, monitor, "RC", bears);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, bears) && intent.ToZone == ZoneType.Graveyard,
            (intent, _) => preventsMove ? null : intent with { ToZone = ZoneType.Exile }, oneShot: true));
        await ScenarioKit.Cast(game, game.Alice, "Murder", "1BB", bears);
        await game.ResolveAsync();
        if (!preventsMove)
        {
            bears.Zone.Should().Be(ZoneType.Exile);
            game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield);
        }

        await game.ResolveAsync();

        game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBlock).Should().Be(preventsMove);
    }
}
