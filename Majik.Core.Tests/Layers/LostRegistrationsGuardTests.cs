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
/// CR 611.3a, 613.1f — whole-pool guard: every casting restriction and rule-changing effect a permanent
/// installs names that permanent, and none of its effects applies while it has lost all abilities. Every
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
        var (casting, rules) = (0, 0);
        foreach (var name in names)
        {
            try
            {
                var (c, r) = await Check(name, failures);
                casting += c;
                rules += r;
            }
            catch (Exception e)
            {
                failures.Add($"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        output.WriteLine($"{names.Count} cards: {casting} casting entries, {rules} rule effects, {failures.Count} failures");
        foreach (var failure in failures) output.WriteLine(failure);
        failures.Should().BeEmpty();
        // The guard looks at something: the casting and rule-effect families are both in the pool.
        casting.Should().BeGreaterThan(10);
        rules.Should().BeGreaterThan(50);
    }

    private static List<object> CastingEntries(TestGame game) =>
        RegistrationInventory.RegistryLists(game.Services.Registries)
            .Where(list => list.Name.StartsWith("Casting.", StringComparison.Ordinal))
            .SelectMany(list => list.Entries).ToList();

    private static List<ContinuousEffect> Rules(TestGame game) =>
        [.. game.Services.Effects.RegisteredEffects.Where(e => e.Layer == Layer.Rules && DefinedEffects.RuleOf(e) is not null)];

    private static async Task<(int Casting, int Rules)> Check(string name, List<string> failures)
    {
        using var game = new TestGame();
        if (game.Game.CreateCard(game.Alice, name) is not Permanent permanent) return (0, 0);
        game.Place(game.Alice, permanent, ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueFromPile((ICard?)null);
        script.QueueYesNo(false);
        script.QueueCardName("Walking Ballista");
        var entriesBefore = CastingEntries(game);
        var rulesBefore = Rules(game);
        using var scope = game.Game.EnterScope();
        var player = game.Alice;
        await game.Services.Zones.MoveCardAsync(permanent, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(player, null, game.Context(player), Array.Empty<IReadOnlyList<object>>()), player);
        // An Aura with nothing to enchant stays in hand (CR 303.4g): what it registers does not depend on a host.
        if (permanent.Zone != ZoneType.Battlefield) game.Place(player, permanent);
        permanent.Zone.Should().Be(ZoneType.Battlefield);

        var entries = CastingEntries(game).Where(e => !entriesBefore.Contains(e)).ToList();
        foreach (var entry in entries)
            if (entry is not ITuple tuple || !ReferenceEquals(tuple[tuple.Length - 1], permanent))
                failures.Add($"{name}: a casting entry names no source: {entry}");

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
        return (entries.Count, rules.Count);
    }
}
