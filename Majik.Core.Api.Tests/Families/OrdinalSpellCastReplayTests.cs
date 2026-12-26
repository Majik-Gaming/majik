using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OrdinalSpellCastReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondSpellFiringSurvivesSavingAndReplaying(int seats)
    {
        const string name = "Monk of the Open Hand";
        var table = Position();
        using var facade = table.Facade;
        var first = table.In(table.Alice, ZoneType.Hand, "Memnite");
        var second = table.In(table.Alice, ZoneType.Hand, "Ornithopter");
        var announced = new HashSet<Guid>();
        GameSnapshot? waiting = null;
        await table.RunAsync(prompt =>
        {
            if (waiting is null && facade.LiveStack.Count == 2)
            {
                var firing = facade.LiveStack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle().Which;
                firing.Controller.Should().BeSameAs(table.Alice);
                waiting = facade.SaveSnapshot();
            }

            foreach (var card in new[] { first, second })
                if (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true && announced.Add(card.InstanceId))
                    return LiveTable.Cast(card);
            return null;
        });

        table.Problems.Should().BeEmpty();
        waiting.Should().NotBeNull();
        Counters(table.In(table.Alice, ZoneType.Battlefield, name)).Should().Be(1);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(waiting))!,
            () => Position().Facade, game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        replay.LiveStack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle().Which.Controller.Should().BeSameAs(replay.Alice);
        for (var pass = 0; pass < 2 * replay.Seats.Count; pass++)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        replay.LiveStack.IsEmpty.Should().BeTrue();
        Counters(replay.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name)).Should().Be(1);

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Memnite", "Ornithopter"], Battlefield: [name]);
            var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        static int Counters(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);
    }
}
