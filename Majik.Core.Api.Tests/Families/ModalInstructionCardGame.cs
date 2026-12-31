using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Play the real modal ability with the event and observation of its selected instruction.</summary>
internal static class ModalInstructionCardGame
{
    private static readonly ModalTriggeredLineFamily Family = new();

    internal static async Task Play(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = PrintedLines.Of(card).Where(line => line.IsModal && Family.Read(card, line) is not null).ToArray();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var reading = Family.Read(card, line)!;
            var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.DefineOn(card, reading)!.Value));
            var modal = Assert.IsType<EffectDef.Modal>(frame.Effect);
            var row = TriggerProduct.EventOf(frame.When);
            Assert.NotNull(row);
            var occurrence = TriggerEventGame.All.FirstOrDefault(witness => witness.Id == row!.Id);
            Assert.True(occurrence is not null, $"No game for event {row!.Id}.");
            var head = line.Parts[0].Text.Split(", choose ", StringSplitOptions.None)[0];
            if (frame.Word is { } word) head = head[(word.Length + " — ".Length)..];
            Assert.True(modal is { Min: 0 or 1, Max: 1 } && frame.If is null, $"No combined-mode or condition game for {name}.");
            for (var index = 0; index < modal.Modes.Count; index++)
            {
                var mode = modal.Modes[index];
                var single = new TriggeredAbilityDef(frame.When, mode.Effect, mode.Targets);
                var instruction = ModalAbilityInstructions.InstructionFor(single);
                Assert.NotNull(instruction);
                var observer = TriggerInstructionGame.All.FirstOrDefault(witness => witness.Id == instruction!.Id);
                Assert.True(observer is not null, $"No game for instruction {instruction!.Id}.");
                int[] seatCounts = Table.RequestedSeats >= 4 ? [4] : [2, 4];
                for (var half = 0; half < occurrence.Halves; half++)
                foreach (var seats in seatCounts)
                {
                    using var game = Table.New(atLeast: seats, deck: Enumerable.Repeat("Forest", 20).ToArray());
                    var you = game.Alice;
                    var source = (Permanent)game.Place(you, name, occurrence.StartsIn(half));
                    var words = SliceInfo.Lower(mode.Text.TrimEnd('.'));
                    observer.ArrangeFor(occurrence, game, you, source, head, words);
                    var agent = game.Script(you);
                    for (var i = 0; i < 16; i++)
                        if (modal.Min == 0) agent.QueueModes(index);
                        else agent.QueueMode(index);
                    var checks = 0;
                    await occurrence.CauseHalf(half, game, you, source, head, () =>
                    {
                        var check = observer.WatchFor(occurrence, game, you, source, head, words);
                        return times =>
                        {
                            Assert.True(times > 0);
                            check(times);
                            checks++;
                        };
                    });
                    Assert.Equal(1, checks);
                    await observer.Finish(game, you);
                }
            }
        }
    }
}
