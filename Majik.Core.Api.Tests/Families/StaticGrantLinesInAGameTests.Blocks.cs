using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGrantLinesInAGameTests
{
    internal static bool IsBlockedQuote(string quote) =>
        quote.StartsWith("Whenever this creature becomes blocked by a creature, ", StringComparison.Ordinal);

    internal static async Task<(int Power, int Toughness, int Firings)> ResolveBlockedQuote(
        TestGame game, Player attacker, Player defender, Permanent bearer)
    {
        var first = Bear(game, defender);
        var second = Bear(game, defender);
        var power = bearer.GetEffectivePower();
        var toughness = bearer.GetEffectiveToughness();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await Declare(game, attacker, (bearer, defender));
        game.Game.Combat!.DeclareBlockers([new BlockerDeclaration(first, bearer), new(second, bearer)]);
        await DefendingPlayerDamageInAGameTests.Announce(game, attacker);
        await game.ResolveAsync();
        var firings = fired.Select(entry => entry.Ability).OfType<TriggeredAbility>().Where(entry => entry.Source == bearer).ToArray();
        Assert.All(firings, ability => Assert.Same(attacker, ability.Controller));
        return (bearer.GetEffectivePower() - power, bearer.GetEffectiveToughness() - toughness, firings.Length);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RetaliationGrantsTheTriggerToCreaturesThatEnterLater(int seats)
    {
        using var game = Seats(seats);
        var retaliation = (Permanent)game.Place(game.Alice, "Retaliation");
        var late = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await Enter(game, game.Alice, late);
        Assert.Single(late.EffectiveAbilities.OfType<ITriggeredAbility>());
        await game.RunTurnAsync(game.Alice, turn: 2);
        Assert.Equal((2, 2, 2), await ResolveBlockedQuote(game, game.Alice, game.Players[^1], late));
        game.Leave(retaliation, ZoneType.Graveyard);
        Assert.Empty(late.EffectiveAbilities.OfType<ITriggeredAbility>());
    }
}
