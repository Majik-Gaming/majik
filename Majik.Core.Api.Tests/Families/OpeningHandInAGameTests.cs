using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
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
        var frame = Assert.IsType<OpeningHandActionDef>(NamedCardFactory.DefinitionOf(name)!.Faces[0].Abilities
            .Single(ability => ability is OpeningHandActionDef));
        Assert.Single(lines);
        foreach (var taken in new[] { true, false })
        {
            var table = LiveTable.Create(new Seat(Hand: [name]), new Seat());
            table.KeepOpeningHands = true;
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

            await table.RunAsync(_ => null);

            table.Problems.Should().BeEmpty();
            asked.Should().Be(1, "the owner is asked once, before the first turn (CR 103.6)");
            var revealed = events.OfType<CardRevealedEvent>().Count(e => e.Card.Name == name);
            var began = table.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == name);
            if (frame.Effect is null)
            {
                began.Should().Be(taken ? 1 : 0, "beginning the game with it on the battlefield is a may (CR 103.6a)");
                revealed.Should().Be(0);
                continue;
            }

            began.Should().Be(0, "a revealed card stays in the hand (CR 103.6b)");
            revealed.Should().Be(taken ? 1 : 0, "a declined card is revealed to nobody");
            CheckInstruction(table, frame.Effect, taken, looked);
        }
    }

    // A new instruction needs its own check here: a card whose instruction nothing checks proves nothing.
    private static void CheckInstruction(LiveTable table, EffectDef instruction, bool taken, int looked)
    {
        switch (instruction)
        {
            case EffectDef.LookAndDistribute look:
                looked.Should().Be(taken ? look.Count : 0);
                table.Alice.Zones.Exile.Count.Should().Be(looked, "none was kept, so the rest are exiled");
                break;
            case EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed count }:
                table.Alice.Zones.Battlefield.GetCards().Count().Should().Be(taken ? count.Value : 0,
                    "the delayed ability makes its tokens once, at the moment it names (CR 603.7b)");
                table.Facade.Seats.Where(seat => seat != table.Alice)
                    .SelectMany(seat => seat.Zones.Battlefield.GetCards()).Should().BeEmpty();
                break;
            default:
                Assert.Fail($"No check for the instruction {instruction}.");
                break;
        }
    }
}
