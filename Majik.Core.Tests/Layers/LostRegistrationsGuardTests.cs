using System.Runtime.CompilerServices;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// CR 611.3a, 613.1f — whole-pool guard: every casting, activation, attack and untap-step rule and every
/// rule-changing effect a permanent installs names that permanent, and none of its effects applies while it has lost all abilities. Every
/// implemented permanent enters a game, so a new one is covered without being listed.
/// </summary>
[Trait("Category", "Guard")]
public sealed class LostRegistrationsGuardTests(ITestOutputHelper output)
{
    [Fact]
    public async Task EveryImplementedPermanent_SaysNothingThroughItsStandingRulesWhileItHasNoAbilities()
    {
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        names.Should().HaveCountGreaterThan(2000);

        var failures = new List<string>();
        var (rules, stored) = (0, new Dictionary<string, int>(StringComparer.Ordinal));
        foreach (var name in names)
        {
            try
            {
                rules += await Check(name, failures, stored);
            }
            catch (Exception e)
            {
                failures.Add($"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        output.WriteLine($"{names.Count} cards: {rules} rule effects, {failures.Count} failures");
        foreach (var (store, count) in stored.OrderBy(s => s.Key)) output.WriteLine($"{store}: {count}");
        foreach (var failure in failures) output.WriteLine(failure);
        failures.Should().BeEmpty();
        // The guard looks at something: each family is in the pool.
        stored.GetValueOrDefault("Casting").Should().BeGreaterThan(10);
        stored.GetValueOrDefault("Activations").Should().BeGreaterThan(5);
        stored.GetValueOrDefault("AttackRestrictions").Should().BeGreaterThan(2);
        stored.GetValueOrDefault("UntapSteps").Should().BeGreaterThan(0);
        rules.Should().BeGreaterThan(50);
    }

    // The stores whose entries say whose ability they are. A "next untap step" entry is only a resolution's.
    private static readonly string[] Stores = ["Casting", "Activations", "AttackRestrictions", "UntapSteps"];

    private static List<(string Store, object Entry)> StoreEntries(TestGame game) =>
        RegistrationInventory.RegistryLists(game.Services.Registries)
            .Where(list => Stores.Contains(list.Name.Split('.')[0]) && list.Name != "UntapSteps.NextUntapSkips")
            .SelectMany(list => list.Entries.Select(entry => (list.Name.Split('.')[0], entry))).ToList();

    private static Permanent? SourceOf(object entry) => entry switch
    {
        ITuple tuple => tuple[tuple.Length - 1] as Permanent,
        UntapStepRestrictions.UntapCountCap cap => cap.Source,
        _ => null,
    };

    private static List<ContinuousEffect> Rules(TestGame game) =>
        [.. game.Services.Effects.RegisteredEffects.Where(e => e.Layer == Layer.Rules && DefinedEffects.RuleOf(e) is not null)];

    private static async Task<int> Check(string name, List<string> failures, Dictionary<string, int> stored)
    {
        using var game = new TestGame();
        if (game.Game.CreateCard(game.Alice, name) is not Permanent permanent) return 0;
        game.Place(game.Alice, permanent, ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueFromPile((ICard?)null);
        script.QueueYesNo(false);
        script.QueueCardName("Walking Ballista");
        var entriesBefore = StoreEntries(game);
        var rulesBefore = Rules(game);
        using var scope = game.Game.EnterScope();
        var player = game.Alice;
        game.AnswerReadAhead(player, permanent);
        await game.Services.Zones.MoveCardAsync(permanent, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(player, null, game.Context(player), Array.Empty<IReadOnlyList<object>>()), player);
        // An Aura with nothing to enchant stays in hand (CR 303.4g): what it registers does not depend on a host.
        if (permanent.Zone != ZoneType.Battlefield) game.Place(player, permanent);
        permanent.Zone.Should().Be(ZoneType.Battlefield);

        foreach (var (store, entry) in StoreEntries(game).Where(e => !entriesBefore.Contains(e)))
        {
            stored[store] = stored.GetValueOrDefault(store) + 1;
            if (!ReferenceEquals(SourceOf(entry), permanent))
                failures.Add($"{name}: a {store} entry names no source: {entry}");
        }

        var rules = Rules(game).Except(rulesBefore).ToList();
        foreach (var rule in rules)
            if (rule.StaticAbilityOf is null && rule.StandingSource is null)
                failures.Add($"{name}: {DefinedEffects.RuleOf(rule)!.GetType().Name} names no source");
        var inForce = rules.Select(game.Services.Effects.IsInForce).ToList();

        var lose = AbilityEffects.LoseAll(permanent);
        game.Services.Effects.Register(lose);
        // What it lost: a rule another effect gave it back is not its own.
        if (permanent.HasLostItsOwnAbilities)
            foreach (var rule in rules)
                if (ReferenceEquals(rule.StaticAbilityOf ?? rule.StandingSource, permanent)
                    && game.Services.Effects.IsInForce(rule))
                    failures.Add($"{name}: {DefinedEffects.RuleOf(rule)!.GetType().Name} still applies");

        game.Services.Effects.Unregister(lose);
        var again = rules.Select(game.Services.Effects.IsInForce).ToList();
        if (!inForce.SequenceEqual(again)) failures.Add($"{name}: recovery does not restore what applied");
        return rules.Count;
    }
}
