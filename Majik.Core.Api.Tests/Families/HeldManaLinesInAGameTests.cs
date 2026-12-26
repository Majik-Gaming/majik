using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The lines "{T}: Add {X} or {Y}. This land doesn't untap during your next untap step." (CR 605.1a, 502.3). Every card with a
/// definition that prints one is played in a real game once for each colour, at two and four seats: it adds exactly that mana,
/// stays tapped through its controller's next untap step, and untaps in the one after. Its painless mana holds nothing.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("tap-for-mana-and-hold")]
public sealed class HeldManaLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("tap-for-mana-and-hold");

    public static TheoryData<string> Cards() => Family.Cards();

    private static TestGame Game()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 10)]);
        return new TestGame(alice: Seat(), bob: Seat());
    }

    public static IPlaysLine LineGame => CardLineGame.OfCard(Plays);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryHeldManaLine_HoldsItsLandThroughItsControllersNextUntapStepOnly(string name) => Plays(name);

    private static async Task Plays(string name)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        var printed = line.Parameters.Split(" or ").Select(ManaCost.Parse).ToList();
        foreach (var seats in new[] { 2, 4 })
        {
            using var table = TestGame.AtLeastSeats(seats);
            foreach (var mana in printed)
            {
                using var game = Game();
                var you = game.Alice;
                var land = (Permanent)game.Place(you, name);
                var ability = land.Abilities.OfType<ManaAbility>().Where(a => a.ManaGenerated == mana)
                    .Should().ContainSingle($"{name} adds that mana one way").Subject;

                await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, ability));
                you.ManaPool.Counts.Should().Be(ManaCounts.Of(mana));
                land.IsTapped.Should().BeTrue();

                await game.RunTurnAsync(you, 2);
                land.IsTapped.Should().BeTrue($"{name} doesn't untap during its controller's next untap step (CR 502.3)");
                await game.RunTurnAsync(you, 2 + seats);
                land.IsTapped.Should().BeFalse("only the next untap step is named");
            }

            // The painless ability holds nothing.
            using (var game = Game())
            {
                var you = game.Alice;
                var land = (Permanent)game.Place(you, name);
                var painless = land.Abilities.OfType<ManaAbility>().Single(a => !printed.Contains(a.ManaGenerated));
                await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, painless));
                await game.RunTurnAsync(you, 2);
                land.IsTapped.Should().BeFalse();
            }
        }
    }
}
