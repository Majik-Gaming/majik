using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Tests.Definitions.Cases;
using Xunit;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class DepartureCaseTests
{
    private const string Face = "Planted, the Watcher";
    private const string Dies = "When this creature dies, draw a card.";

    [Theory]
    [InlineData("Crow of Dark Tidings")]
    [InlineData("Stitcher's Supplier")]
    public void AnEntryOrDeathMillUsesTheSharedDeathCaseOnce(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var expected = DepartureCases.All.For(name, card.OracleText);
        expected.Declaration.Should().EndWith(nameof(MillCohortDepartureCases));
        expected.Firings.Should().Be(DepartureFirings.Dies);
    }

    [Theory]
    [InlineData("named twice", "FirstName", "SecondName")]
    [InlineData("two rules", "FirstRule", "SecondRule")]
    [InlineData("name and rule", "FirstName", "FirstRule")]
    public void TwoClaimsFailWithTheFaceAndBothOriginsInEitherOrder(string overlap, string first, string second)
    {
        DepartureCase[] cases = overlap switch
        {
            "named twice" => [new FirstName(), new SecondName()],
            "two rules" => [new FirstRule(), new SecondRule()],
            _ => [new FirstName(), new FirstRule()],
        };

        string Message(IEnumerable<DepartureCase> declarations)
        {
            var resolve = () => DepartureCases.Resolve(declarations).For(Face, Dies);
            return resolve.Should().Throw<InvalidOperationException>().Which.Message;
        }

        var message = Message(cases);
        message.Should().Be(Message(cases.Reverse())).And.Contain(Face).And.Contain(first).And.Contain(second);
        if (overlap != "named twice") message.Should().Contain(Dies);
    }

    [Fact]
    public void DistinctLinesAddTheirFiringsEvenWhenTheTextIsIdentical()
    {
        var cases = DepartureCases.Resolve([new FirstRule(), new SoulshiftDepartureCase()]);
        var result = cases.For(Face, $"{Dies}\nSoulshift 4, soulshift 4 (Reminder.)\n{Dies}");

        result.Declaration.Should().NotBeNull();
        result.Firings.Should().Be(new DepartureFirings(4, 4, 0));
    }

    [Theory]
    [InlineData(Dies)]
    [InlineData("When Planted dies, its owner gains 1 life.")]
    [InlineData("When Planted, the Watcher is put into a graveyard from anywhere, draw a card.")]
    [InlineData("Whenever this creature leaves the battlefield, gain 1 life.")]
    [InlineData("When you sacrifice this artifact, draw a card.")]
    [InlineData("When this creature is exiled, draw a card.")]
    [InlineData("Soulshift 4 (Reminder.)")]
    public void PrintedSelfDepartureWithoutACaseFails(string text)
    {
        var resolve = () => DepartureCases.Resolve([]).For(Face, text);

        resolve.Should().Throw<InvalidOperationException>().WithMessage($"*{Face}*no departure case*{text}*");
    }

    [Theory]
    [InlineData("Whenever another creature dies, draw a card.")]
    [InlineData("Whenever a creature leaves the battlefield, draw a card.")]
    [InlineData("Sacrifice this artifact: Draw a card.")]
    [InlineData("This creature has soulshift 4 as long as it is tapped.")]
    public void TextThatDoesNotNameItsOwnDepartureNeedsNoDeclaration(string text) =>
        DepartureCases.Resolve([]).For(Face, text).Declaration.Should().BeNull();

    [Theory]
    [InlineData("When this creature dies, create a 0/1 white Goat creature token.", true)]
    [InlineData("When this creature dies, create a tapped 2/2 colorless Robot artifact creature token.", true)]
    [InlineData("When another creature dies, create a tapped 2/2 colorless Robot artifact creature token.", false)]
    [InlineData("Whenever Planted dies, create two 1/1 white Spirit creature tokens with flying.", true)]
    [InlineData("When this creature dies, create two 0/1 colorless Eldrazi Spawn creature tokens. They have \"Sacrifice this token: Add {C}.\"", true)]
    [InlineData("When this creature dies, create a 1/1 colorless Phyrexian Mite artifact creature token with toxic 1 and \"This token can't block.\"", true)]
    [InlineData("When this creature dies, create Fixture, the Returned, a legendary 5/5 colorless Golem artifact creature token.", true)]
    [InlineData("When this creature dies, create Fixture, a legendary 5/5 colorless Golem artifact creature tokens.", false)]
    [InlineData("When this creature dies, create a 3/3 blue Fish creature token with \"When this token dies, create a 1/1 blue Shark creature token with 'This token can't block.'\"", true)]
    [InlineData("When another creature dies, create a 1/1 white Spirit creature token.", false)]
    [InlineData("When this creature dies, create a 1/1 white Spirit creature tokens.", false)]
    [InlineData("When this creature dies, create two 1/1 white Spirit creature tokens, then draw a card.", false)]
    public void FixedCreatureTokenDeathCase_RequiresAWholePrintedSelfDeath(string line, bool matches) =>
        new FixedCreatureTokenDepartureCase().Match(Face, line).Should()
            .Be(matches ? DepartureFirings.Dies : null);

    [Theory]
    [InlineData("When this Aura leaves the battlefield, create a 1/1 white Spirit creature token with flying.", true)]
    [InlineData("When another Aura leaves the battlefield, create a 1/1 white Spirit creature token with flying.", false)]
    [InlineData("When this creature leaves the battlefield, create a 0/1 colorless Eldrazi Spawn creature token with \"Sacrifice this token: Add {C}.\"", true)]
    [InlineData("When another creature leaves the battlefield, create a 0/1 colorless Eldrazi Spawn creature token with \"Sacrifice this token: Add {C}.\"", false)]
    public void FixedCreatureTokenDepartureCase_CoversEveryWayTheAuraOrCreatureLeaves(string line, bool matches) =>
        new FixedCreatureTokenDepartureCase().Match(Face, line).Should()
            .Be(matches ? new DepartureFirings(1, 1, 1) : null);

    [Theory]
    [InlineData("When this creature dies, discover 4.", true)]
    [InlineData("When Planted dies, you may pay {2}{G}. If you do, discover 4. (Reminder text.)", true)]
    [InlineData("When another creature dies, you may pay {4}. If you do, discover 4.", false)]
    [InlineData("When this creature dies, you may pay {4}. When you do, discover 4.", false)]
    public void ADiscoverOnSelfDeathFiresOnceEvenWhenItsEffectRequiresPayment(string line, bool matches) =>
        new DiesDiscoverDepartureCase().Match(Face, line).Should()
            .Be(matches ? DepartureFirings.Dies : null);

    [Theory]
    [InlineData(nameof(Departure.Graveyard), 0, 1)]
    [InlineData(nameof(Departure.Graveyard), 1, 2)]
    [InlineData(nameof(Departure.Graveyard), 2, 2)]
    [InlineData(nameof(Departure.Exile), 1, 1)]
    public void MissingDoubledAndWrongDestinationFiringsNameTheFaceAndDeparture(string scenario, int printed, int copied)
    {
        var departure = Enum.Parse<Departure>(scenario);
        var expected = DepartureCases.Resolve([new FirstName()]).For(Face, Dies);

        expected.FiringProblem(Face, departure, printed, copied).Should().Contain(Face).And.Contain(departure.ToString());
    }

    [Fact]
    public void UndeclaredFiringsAndNewlyBuiltWatchersFail()
    {
        var noCase = DepartureCases.Resolve([]).For(Face, "");
        noCase.FiringProblem(Face, Departure.Sacrificed, 1, 1).Should()
            .Contain(Face).And.Contain(nameof(Departure.Sacrificed)).And.Contain("no departure case");

        var pending = DepartureCases.Resolve([new Pending()]).For(Face, Dies);
        pending.WatcherProblem(Face, Departure.Graveyard, hasWatcher: false).Should().BeNull();
        pending.WatcherProblem(Face, Departure.Graveyard, hasWatcher: true).Should()
            .Contain(Face).And.Contain(nameof(Departure.Graveyard)).And.Contain(nameof(Pending));
    }

    [Theory]
    [InlineData(typeof(NoDefault), "parameterless constructor")]
    [InlineData(typeof(Open<>), "open generic")]
    [InlineData(typeof(Throws), "constructor threw")]
    public void AnUnusableCaseFailsByName(Type type, string reason)
    {
        var instantiate = () => DefinitionCases.Instantiate<DepartureCase>([type]);

        instantiate.Should().Throw<InvalidOperationException>().WithMessage($"*{type.FullName}*{reason}*");
    }

    private sealed class FirstName : DepartureCase.Named
    {
        internal override IEnumerable<NamedDeparture> Faces() => [new(Face, DepartureFirings.Dies)];
    }

    private sealed class SecondName : DepartureCase.Named
    {
        internal override IEnumerable<NamedDeparture> Faces() => [new(Face, default)];
    }

    private sealed class Pending : DepartureCase.Named
    {
        internal override IEnumerable<NamedDeparture> Faces() => [NamedDeparture.NotBuilt(Face, "The printed trigger is still unproved.")];
    }

    private sealed class FirstRule : DepartureCase.LineRule
    {
        internal override DepartureFirings? Match(string face, string line) => line == Dies ? DepartureFirings.Dies : null;
    }

    private sealed class SecondRule : DepartureCase.LineRule
    {
        internal override DepartureFirings? Match(string face, string line) => line == Dies ? DepartureFirings.Dies : null;
    }

    private sealed class NoDefault(string face) : DepartureCase.Named
    {
        internal override IEnumerable<NamedDeparture> Faces() => [new(face, default)];
    }

    private sealed class Open<T> : DepartureCase.Named
    {
        internal override IEnumerable<NamedDeparture> Faces() => [];
    }

    private sealed class Throws : DepartureCase.Named
    {
        public Throws() => throw new ArgumentException("Planted construction failure.");
        internal override IEnumerable<NamedDeparture> Faces() => [];
    }
}
