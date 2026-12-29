using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// "Sacrifice this artifact: Destroy each nonland permanent with mana value equal to the number of charge counters on
/// this artifact." in a real game: the counters are read as the artifact last was (CR 113.7a, 608.2h).
/// </summary>
public sealed class CounterSweepInAGameTests
{
    public static TheoryData<string, string> Sweepers => new() { { "Ratchet Bomb", "" }, { "Engineered Explosives", "2" } };

    [Theory]
    [MemberData(nameof(Sweepers))]
    public async Task DestroysEveryPlayersNonlandPermanentsOfThatManaValue_AndIsSacrificed(string name, string mana)
    {
        using var game = new TestGame();
        var sweeper = (Permanent)game.Place(game.Alice, name);
        using (game.Game.EnterScope()) Majik.Core.Services.CountersService.Add(sweeper, CounterType.Charge, 2);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Mind Stone");
        var bauble = game.Place(game.Alice, "Mishra's Bauble");
        var giant = game.Place(game.Alice, "Hill Giant");
        var mountain = game.Place(game.Alice, "Mountain");
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        await Sweep(game, sweeper, mana);

        new[] { sweeper.Zone, mine.Zone, theirs.Zone }.Should().OnlyContain(zone => zone == ZoneType.Graveyard);
        new[] { bauble.Zone, giant.Zone, mountain.Zone }.Should().OnlyContain(zone => zone == ZoneType.Battlefield);
        sacrificed.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [MemberData(nameof(Sweepers))]
    public async Task WithNoCounters_DestroysManaValueZeroAndNoLand(string name, string mana)
    {
        using var game = new TestGame();
        var sweeper = (Permanent)game.Place(game.Alice, name);
        var bauble = game.Place(game.Bob, "Mishra's Bauble");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var mountain = game.Place(game.Bob, "Mountain");

        await Sweep(game, sweeper, mana);

        bauble.Zone.Should().Be(ZoneType.Graveyard);
        new[] { bears.Zone, mountain.Zone }.Should().OnlyContain(zone => zone == ZoneType.Battlefield);
    }

    private static async Task Sweep(TestGame game, Permanent sweeper, string mana)
    {
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        var ability = sweeper.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<AdditionalCost>().Any(c => c.CostType == AdditionalCostType.Sacrifice));
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
    }
}
