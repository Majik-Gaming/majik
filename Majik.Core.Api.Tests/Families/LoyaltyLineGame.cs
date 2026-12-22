using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="LoyaltyLineFamily"/>: the card is on the battlefield by name and its loyalty ability
/// is activated in the seating a scenario says. Its cost is paid as counters at once (CR 606.4), the token arrives under
/// its controller only (CR 109.5, 111.2) and no second loyalty ability is taken this turn (CR 606.3).
/// </summary>
internal static class LoyaltyLineGame
{
    private static readonly LoyaltyLineFamily Family =
        (LoyaltyLineFamily)FamilyRegistry.LineFamily(LoyaltyLineFamily.FamilyName);

    internal static LoyaltyAbilityDef Read(string name)
    {
        var reading = ((WholeLineFamily)Family).LinesOf(name).Should().ContainSingle($"{name} prints one such line").Which.Reading;
        return (LoyaltyAbilityDef)Family.Define(reading)!.Value.Single();
    }

    internal static LoyaltyAbility Ability(Permanent walker, LoyaltyAbilityDef node) =>
        walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == node.Change);

    internal static Task<bool> Activate(TestGame game, Player player, Permanent walker, LoyaltyAbilityDef node) =>
        game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(Ability(walker, node), []));

    internal static List<Permanent> Tokens(Player player, LoyaltyAbilityDef node)
    {
        var token = (EffectDef.CreateCreatureTokens)node.Effect;
        return [.. player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken && CurrentTypes.HasSubtype(p, token.Subtypes[0]))];
    }

    /// <summary>The token is the printed one, whatever a static of the card adds to it with counters.</summary>
    internal static void IsPrintedToken(Permanent made, LoyaltyAbilityDef node)
    {
        var token = (EffectDef.CreateCreatureTokens)node.Effect;
        var counters = made.Counters.Count(CounterType.PlusOnePlusOne);
        (made.GetEffectivePower() - counters).Should().Be(token.Power);
        (made.GetEffectiveToughness() - counters).Should().Be(token.Toughness);
        CardColors.GetColors(made).Should().Equal(token.Colors);
        // The family also reads "with flying": a token has it only when its line says so.
        made.HasEffectiveKeyword("Flying").Should().Be(token.Keywords.Contains("Flying"));
    }

    private static async Task<(TestGame Game, Table Table, Permanent Walker, LoyaltyAbilityDef Node, int Loyalty)> Arrange(
        string name, Variant variant)
    {
        var node = Read(name);
        var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var walker = table.Put(name);
        game.SetTurn(table.You);
        await game.ResolveAsync();
        return (game, table, walker, node, walker.GetEffectiveLoyalty()!.Value);
    }

    internal static async Task Plays(string name, Variant variant)
    {
        var (game, table, walker, node, loyalty) = await Arrange(name, variant);
        using var owned = game;
        var you = table.You;
        Tokens(you, node).Should().BeEmpty();

        (await Activate(game, you, walker, node)).Should().BeTrue($"{name}'s ability is activated");
        walker.GetEffectiveLoyalty().Should().Be(loyalty + node.Change, "the cost is paid at once (CR 606.4)");
        Tokens(you, node).Should().BeEmpty("the effect waits for resolution (CR 608.2)");
        await game.ResolveAsync();

        IsPrintedToken(Tokens(you, node).Should().ContainSingle().Which, node);
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
            Tokens(other, node).Should().BeEmpty($"{other.Name} did not control the ability");
        (await Activate(game, you, walker, node)).Should().BeFalse("one loyalty ability each turn (CR 606.3)");
    }

    /// <summary>CR 113.7a: the walker leaves with its ability on the stack, and the token is still made.</summary>
    internal static async Task LeavesWithItsAbilityOnTheStack(string name, Variant variant)
    {
        var (game, table, walker, node, _) = await Arrange(name, variant);
        using var owned = game;
        (await Activate(game, table.You, walker, node)).Should().BeTrue();
        ScenarioKit.Leave(game, walker, ZoneType.Graveyard);
        await game.ResolveAsync();
        IsPrintedToken(Tokens(table.You, node).Should().ContainSingle().Which, node);
    }
}
