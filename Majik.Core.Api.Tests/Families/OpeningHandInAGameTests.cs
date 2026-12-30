using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays each opening-hand line (CR 103.6): taken and declined, with the card in the starting player's opening
/// hand.</summary>
[PlaysFamily(OpeningHandFamily.FamilyName)]
[Trait("NotAGuard", "plays each opening-hand action")]
public sealed class OpeningHandInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(OpeningHandFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play);
    public static bool Plays(CardEntity card, PrintedLine line) => Frame(card, line) is { } frame
        && NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    private static AbilityDef? Frame(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.DefineOn(card, reading) is [var frame] ? frame : null;

    public static TheoryData<string> Cards() => Family.Cards();

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public async Task EachActionIsTakenOrLeftAsItsOwnerAnswers(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var seating = Table.SeatAtLeast(seats);
            await Play(name, Family.LinesOf(name));
        }
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        // What is expected comes from the printed words, never from the definition under test.
        var text = Assert.Single(lines).Text;
        var begins = text.StartsWith("If this card is in your opening hand", StringComparison.Ordinal);
        var theFirstUpkeep = text.Contains("beginning of the first upkeep", StringComparison.Ordinal);
        // The starting player takes it and leaves it; another player takes it, whose first upkeep is not the game's.
        foreach (var (taken, holderStarts) in new[] { (true, true), (false, true), (true, false) })
        {
            var held = new Seat(Hand: [name]);
            var table = LiveTable.Create(holderStarts ? held : new Seat(), holderStarts ? new Seat() : held);
            table.KeepOpeningHands = true;
            var holder = holderStarts ? table.Alice : table.Bob;
            var events = new List<GameEvent>();
            table.Facade.EventBus.SubscribeAll(events.Add);
            var asked = 0;
            table.Observe = prompt =>
            {
                if (prompt.YesNoView?.SourceCardName != name) return;
                asked++;
                table.YesNoAnswer = taken;
            };
            var looked = 0;
            table.LibraryPickAnswer = prompt =>
            {
                looked = (prompt.Candidates ?? prompt.LibraryView)!.Count;
                return new ChooseLibraryPickCommand(null);
            };
            var turn = 0;
            Guid? active = null;
            int? happenedOn = null;
            GameCommand? Note(PromptDto _)
            {
                if (active != table.Facade.ActivePlayerId) (active, turn) = (table.Facade.ActivePlayerId, turn + 1);
                if (!begins && (holder.Zones.Exile.Count > 0 || holder.Zones.Battlefield.GetCards().Any()))
                    happenedOn ??= turn;
                return null;
            }

            await table.RunAsync(Note, Note, maxTurns: holderStarts ? 1 : 2);

            table.Problems.Should().BeEmpty();
            asked.Should().Be(1, "the owner is asked once, before the first turn (CR 103.6)");
            var revealed = events.OfType<CardRevealedEvent>().Count(e => e.Card.Name == name);
            var began = holder.Zones.Battlefield.GetCards().Count(card => card.Name == name);
            if (begins)
            {
                began.Should().Be(taken ? 1 : 0, "beginning the game with it on the battlefield is a may (CR 103.6a)");
                revealed.Should().Be(0);
                continue;
            }

            began.Should().Be(0, "a revealed card stays in the hand (CR 103.6b)");
            revealed.Should().Be(taken ? 1 : 0, "a declined card is revealed to nobody");
            happenedOn.Should().Be(!taken ? null : theFirstUpkeep || holderStarts ? 1 : 2,
                "the first upkeep is the game's, and your first upkeep is your own (CR 603.7b)");
            CheckInstruction(table, holder, text, taken, looked);
        }
    }

    // A new instruction needs its own check here: a card whose instruction nothing checks proves nothing.
    private static void CheckInstruction(LiveTable table, Player holder, string text, bool taken, int looked)
    {
        if (text.Contains("look at the top four cards", StringComparison.Ordinal))
        {
            looked.Should().Be(taken ? 4 : 0);
            holder.Zones.Exile.Count.Should().Be(looked, "none was kept, so the rest are exiled");
        }
        else if (text.Contains("create a 1/1", StringComparison.Ordinal))
        {
            holder.Zones.Battlefield.GetCards().Count().Should().Be(taken ? 1 : 0,
                "the delayed ability makes its token once, at the moment it names (CR 603.7b)");
            table.Facade.Seats.Where(seat => seat != holder)
                .SelectMany(seat => seat.Zones.Battlefield.GetCards()).Should().BeEmpty();
        }
        else Assert.Fail($"No check for the instruction of: {text}");
    }
}
