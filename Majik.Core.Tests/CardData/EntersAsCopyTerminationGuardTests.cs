using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Tests.Helpers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5825 (CR 614.5) — no bound "enter as a copy" line of the pool loops: with a printed one
/// there as a starting position, a second one that enters and takes it returns, asked once.
/// The lines are <see cref="EntersAsCopyPoolGuardTests.Pool"/>'s, so a new one is covered
/// the day the binder reads it.
/// </summary>
[Trait("Category", "Guard")]
public sealed class EntersAsCopyTerminationGuardTests
{
    // A bound line no game can put on a permanent: the back face of a transforming card with no
    // behaviour of its own (Majik.Core.Api.Tests/DeckValidation/missing-faces.tsv). It only shrinks.
    private static readonly string[] NoCardOfItsOwn = ["Lazotep Convert"];

    private static IEnumerable<string> Bound() => EntersAsCopyPoolGuardTests.Pool
        .Where(p => p.Value.Line is not null).Select(p => p.Key).Order(StringComparer.Ordinal);

    public static TheoryData<string> BoundLines()
    {
        var data = new TheoryData<string>();
        foreach (var name in Bound().Except(NoCardOfItsOwn)) data.Add(name);
        return data;
    }

    [Fact]
    public void EveryBoundLineWithoutACardOfItsOwn_IsListed() =>
        Bound().Where(name => EmbeddedCardRepository.Shared.GetByName(name) is null)
            .Should().Equal(NoCardOfItsOwn);

    [Theory]
    [MemberData(nameof(BoundLines))]
    public async Task ASecondOneCopyingAPrintedOne_Returns_AndCopiesOnce(string name)
    {
        var sources = EntersAsCopyPoolGuardTests.Pool[name].Line!.Sources;
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        var holder = sources.From == CopyFrom.Opponent ? game.Alice : game.Bob;
        var printed = sources.Filter is ObjectFilter.GraveyardArrival(ZoneType.Battlefield)
            ? game.Place(holder, name, ZoneType.Battlefield)
            : game.Place(holder, name, sources.Zone);
        if (printed.Zone != sources.Zone) game.Leave(printed, sources.Zone);
        // The printed one is made one of the things its own line names.
        var kind = sources.AnyOf[0];
        if (printed is Permanent there && sources.Zone == ZoneType.Battlefield)
        {
            if (kind.Type is { } type && !there.HasType(type))
                game.Services.Effects.Register(TypeEffects.AddType(there, type));
            if (kind.Subtype is { } subtype && !there.HasSubtype(subtype))
                game.Services.Effects.Register(TypeEffects.AddSubtype(there, subtype));
            if (sources.MinimumPower is { } power && there.GetEffectivePower() < power)
                there.Counters.Add(CounterType.PlusOnePlusOne, power - there.GetEffectivePower());
        }

        var asks = CopyEntryGame.Asks(game, game.Bob,
            (offered, _) => offered.FirstOrDefault(c => ReferenceEquals(c, printed)) ?? offered[0]);

        var second = await Task.Run(() => game.EnterAsync(game.Bob, name)).WaitAsync(HangGuard.Bound);

        second.Zone.Should().Be(ZoneType.Battlefield);
        CopyEntryGame.CopyEffectsOn(game, second).Should().Be(1);
        asks.Should().ContainSingle().Which.Should().Contain(printed);
    }
}
