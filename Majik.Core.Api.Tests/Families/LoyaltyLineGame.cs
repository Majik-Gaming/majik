using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="LoyaltyLineFamily"/>: the card is on the battlefield by name and its loyalty ability
/// is activated in the seating a scenario says. Its cost is paid as counters at once (CR 606.4), the token arrives under
/// its controller only (CR 109.5, 111.2) and no second loyalty ability is taken this turn (CR 606.3). A fight line has one
/// of the controller's creatures fight one of an opponent's (CR 701.14); a mana line adds the chosen color and keeps the
/// controller's creature spell from being countered (CR 101.2).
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

    /// <summary>Every line of the card the family claims.</summary>
    internal static IReadOnlyList<LoyaltyAbilityDef> Reads(string name) =>
        [.. ((WholeLineFamily)Family).LinesOf(name).Select(l => (LoyaltyAbilityDef)Family.Define(l.Reading)!.Value.Single())];

    internal static LoyaltyAbility Ability(Permanent walker, LoyaltyAbilityDef node) =>
        walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == node.Change);

    internal static Task<bool> Activate(TestGame game, Player player, Permanent walker, LoyaltyAbilityDef node) =>
        game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(Ability(walker, node), []));

    internal static List<Permanent> Tokens(Player player, LoyaltyAbilityDef node)
    {
        var token = (EffectDef.CreateCreatureTokens)node.Effect;
        return [.. player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken && CurrentCharacteristics.HasSubtype(p, token.Subtypes[0]))];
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

    private static async Task<(TestGame Game, Table Table, Permanent Walker, int Loyalty)> Arrange(string name, Variant variant)
    {
        var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var walker = table.Put(name);
        game.SetTurn(table.You);
        await game.ResolveAsync();
        return (game, table, walker, walker.GetEffectiveLoyalty()!.Value);
    }

    private static Player Opponent(TestGame game, Player you) => game.Players.First(p => !ReferenceEquals(p, you));

    // The two creatures of a fight line, queued as its targets.
    private static (Permanent Mine, Permanent Theirs) Fighters(TestGame game, Player you)
    {
        var mine = (Permanent)game.Place(you, "Craw Wurm");
        var theirs = (Permanent)game.Place(Opponent(game, you), "Craw Wurm");
        game.Script(you).QueueTargets([mine]);
        game.Script(you).QueueTargets([theirs]);
        return (mine, theirs);
    }

    internal static async Task Plays(string name, Variant variant)
    {
        foreach (var node in Reads(name)) await Plays(name, variant, node, leaves: false);
    }

    /// <summary>CR 113.7a: the walker leaves with its ability on the stack, and its effect still happens.</summary>
    internal static async Task LeavesWithItsAbilityOnTheStack(string name, Variant variant)
    {
        foreach (var node in Reads(name)) await Plays(name, variant, node, leaves: true);
    }

    private static async Task Plays(string name, Variant variant, LoyaltyAbilityDef node, bool leaves)
    {
        var (game, table, walker, loyalty) = await Arrange(name, variant);
        using var owned = game;
        var needsLoyalty = 1 - (loyalty + node.Change);
        if (needsLoyalty > 0)
        {
            walker.Counters.Add(CounterType.Loyalty, needsLoyalty);
            loyalty = walker.GetEffectiveLoyalty()!.Value;
        }
        var you = table.You;
        var additional = LoyaltyAdditionalGame.Arrange(game, you, walker, node.Effect);
        var fighters = node.Effect is EffectDef.Fight ? Fighters(game, you) : default;
        var hits = game.Record<DamageDealtEvent>();
        var mana = you.ManaPool.Total;

        (await Activate(game, you, walker, node)).Should().BeTrue($"{name}'s ability is activated");
        walker.GetEffectiveLoyalty().Should().Be(loyalty + node.Change, "the cost is paid at once (CR 606.4)");
        hits.Should().BeEmpty("the effect waits for resolution (CR 608.2)");
        you.ManaPool.Total.Should().Be(mana);
        if (leaves) ScenarioKit.Leave(game, walker, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (additional is { } reading)
        {
            reading.Check();
            if (!leaves)
                walker.GetEffectiveLoyalty().Should().Be(loyalty + node.Change + reading.ExtraLoyalty);
        }
        else switch (node.Effect)
        {
            case EffectDef.CreateCreatureTokens:
                IsPrintedToken(Tokens(you, node).Should().ContainSingle().Which, node);
                foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
                    Tokens(other, node).Should().BeEmpty($"{other.Name} did not control the ability");
                break;
            case EffectDef.Fight:
                hits.Should().HaveCount(2).And.OnlyContain(h => h.DamageType != DamageType.Combat);
                fighters.Theirs.Zone.Should().Be(ZoneType.Graveyard, "Craw Wurm's power is lethal to it (CR 701.14a)");
                break;
            default:
                you.ManaPool.Total.Should().Be(mana + 1);
                var thopter = await ScenarioKit.Cast(game, you, "Ornithopter", "");
                await ScenarioKit.Cast(game, Opponent(game, you), "Counterspell", "UU", game.Services.Stack.Top!);
                await game.ResolveAsync();
                thopter.Zone.Should().Be(ZoneType.Battlefield, "it can't be countered (CR 101.2)");
                break;
        }

        if (!leaves) (await Activate(game, you, walker, node)).Should().BeFalse("one loyalty ability each turn (CR 606.3)");
    }
}
