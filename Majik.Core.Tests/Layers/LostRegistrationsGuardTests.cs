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
/// CR 611.3a, 613.1f — whole-pool guard: every casting, activation, attack, untap-step, player and draw-skip
/// rule and every rule-changing effect a permanent installs names that permanent; none of them, and no zone
/// play or flash permission, applies while it has lost all abilities. Every implemented permanent enters a
/// game, so a new one is covered without being listed.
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
        stored.GetValueOrDefault("ZonePlays").Should().BeGreaterThan(5);
        stored.GetValueOrDefault("FlashGrants").Should().BeGreaterThan(2);
        stored.GetValueOrDefault("PlayerAbilities").Should().BeGreaterThan(0);
        stored.GetValueOrDefault("SkipDraws").Should().BeGreaterThan(0);
        rules.Should().BeGreaterThan(50);
    }

    // The stores whose entries say whose ability they are. A "next untap step" entry is only a resolution's.
    private static readonly string[] Stores =
        ["Casting", "Activations", "AttackRestrictions", "UntapSteps", "PlayerAbilities", "SkipDraws"];

    // A definition frame's zone or flash permission answers for its own ability (CR 613.7), so it names no
    // source. These two stores are judged by what they allow.
    private static readonly string[] Permissions = ["ZonePlays", "FlashGrants"];

    // Cards a flash permission of the pool could name.
    private static readonly string[] FlashProbes =
    [
        "Grizzly Bears", "Llanowar Elves", "Mausoleum Wanderer", "Shivan Dragon", "Ornithopter", "Bonesplitter",
        "Rancor", "Divination", "Healing Salve",
    ];

    // What the permission and player stores let anyone do now, one line each.
    private static List<string> Allowed(TestGame game, IReadOnlyList<ICard> probes)
    {
        var allowed = new List<string>();
        using var scope = game.Game.EnterScope();
        foreach (var player in game.Players)
        {
            if (PlayerStaticAbilities.HasHexproof(player)) allowed.Add($"{player.Name}: hexproof");
            if (PlayerStaticAbilities.HasShroud(player)) allowed.Add($"{player.Name}: shroud");
            if (PlayerStaticAbilities.HexproofFromQualities(player).Count > 0) allowed.Add($"{player.Name}: hexproof from");
            if (SkipDrawRegistry.ShouldSkipDraw(player)) allowed.Add($"{player.Name}: skips the draw");
            if (LibraryTopPlayPermissions.VisibilityOfTop(player) != LibraryTopVisibility.Hidden)
                allowed.Add($"{player.Name}: sees the top card");
            foreach (var zone in new[] { ZoneType.Library, ZoneType.Graveyard })
                if (ZonePlayPermissions.Holding(player, zone).Count > 0) allowed.Add($"{player.Name}: plays from {zone}");
            foreach (var probe in probes)
                if (FlashGrantRegistry.HasGrantedFlash(probe, player)) allowed.Add($"{player.Name}: flash {probe.Name}");
        }
        return allowed;
    }

    private static List<(string Store, object Entry)> StoreEntries(TestGame game) =>
        RegistrationInventory.RegistryLists(game.Services.Registries)
            .Where(list => Stores.Concat(Permissions).Contains(list.Name.Split('.')[0])
                && list.Name != "UntapSteps.NextUntapSkips")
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
        var probes = FlashProbes.Select(probe => (ICard)game.Place(game.Alice, probe, ZoneType.Hand)).ToList();
        var entriesBefore = StoreEntries(game);
        Allowed(game, probes).Should().BeEmpty("nothing is permitted before the card enters");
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
            if (!Permissions.Contains(store) && !ReferenceEquals(SourceOf(entry), permanent))
                failures.Add($"{name}: a {store} entry names no source: {entry}");
        }

        var rules = Rules(game).Except(rulesBefore).ToList();
        foreach (var rule in rules)
            if (rule.StaticAbilityOf is null && rule.StandingSource is null)
                failures.Add($"{name}: {DefinedEffects.RuleOf(rule)!.GetType().Name} names no source");
        var inForce = rules.Select(game.Services.Effects.IsInForce).ToList();

        var allowed = Allowed(game, probes);
        var lose = AbilityEffects.LoseAll(permanent);
        game.Services.Effects.Register(lose);
        if (permanent.HasLostItsOwnAbilities)
            failures.AddRange(Allowed(game, probes).Select(line => $"{name}: still {line}"));
        // What it lost: a rule another effect gave it back is not its own.
        if (permanent.HasLostItsOwnAbilities)
            foreach (var rule in rules)
                if (ReferenceEquals(rule.StaticAbilityOf ?? rule.StandingSource, permanent)
                    && game.Services.Effects.IsInForce(rule))
                    failures.Add($"{name}: {DefinedEffects.RuleOf(rule)!.GetType().Name} still applies");

        game.Services.Effects.Unregister(lose);
        if (!allowed.SequenceEqual(Allowed(game, probes))) failures.Add($"{name}: recovery does not restore what it permitted");
        var again = rules.Select(game.Services.Effects.IsInForce).ToList();
        if (!inForce.SequenceEqual(again)) failures.Add($"{name}: recovery does not restore what applied");
        return rules.Count;
    }
}
