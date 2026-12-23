using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Thalia's Lieutenant, whose factory is kept: both of its triggers (CR 603.2, 603.6a) in a game, alone and beside
/// Champion of the Parish, which watches the same entries.</summary>
public sealed class ThaliasLieutenantInAGameTests : IDisposable
{
    private const string Lieutenant = "Thalia's Lieutenant";
    private const string Champion = "Champion of the Parish";
    private const string Human = "Elite Vanguard";

    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    private static int Counters(Card card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    [Fact]
    public async Task ItsEntry_PutsACounterOnEachOtherHumanYouControl()
    {
        var humans = new[] { _game.Place(_game.Alice, Human), _game.Place(_game.Alice, Human) };
        var bear = _game.Place(_game.Alice, "Grizzly Bears");
        var theirs = _game.Place(_game.Bob, Human);

        var lieutenant = _game.Enter(_game.Alice, Lieutenant);
        await _game.ResolveAsync();

        humans.Select(Counters).Should().Equal(1, 1);
        (Counters(bear), Counters(theirs), Counters(lieutenant)).Should().Be((0, 0, 0));
    }

    [Fact]
    public async Task AnotherHumanOfYours_PutsACounterOnIt_AndNoOtherEntryDoes()
    {
        var lieutenant = _game.Place(_game.Alice, Lieutenant);

        _game.Enter(_game.Bob, Human);
        _game.Enter(_game.Alice, "Grizzly Bears");
        await _game.ResolveAsync();
        Counters(lieutenant).Should().Be(0);

        _game.Enter(_game.Alice, Human);
        await _game.ResolveAsync();
        Counters(lieutenant).Should().Be(1);
    }

    [Fact]
    public async Task ItAndTheChampionSeeEachOther()
    {
        var champion = _game.Place(_game.Alice, Champion);
        var lieutenant = _game.Enter(_game.Alice, Lieutenant);
        await _game.ResolveAsync();
        Counters(champion).Should().Be(2, "its own trigger and the Lieutenant's");

        _game.Enter(_game.Alice, Champion);
        await _game.ResolveAsync();
        (Counters(champion), Counters(lieutenant)).Should().Be((3, 1));
    }

    // CR 614.1a: the counter the entry trigger puts is one more under Hardened Scales.
    [Fact]
    public async Task HardenedScales_AddsOneToTheChampionsCounter()
    {
        _game.Place(_game.Alice, "Hardened Scales");
        var champion = _game.Place(_game.Alice, Champion);

        _game.Enter(_game.Alice, Human);
        await _game.ResolveAsync();

        Counters(champion).Should().Be(2);
    }
}
