using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticStatusChoiceReplayTests
{
    [Theory]
    [InlineData("Shared Triumph")]
    [InlineData("Patchwork Banner")]
    public async Task SavingAtTheEntryChoiceAllowsIndependentAnswers(string card)
    {
        var table = Position(card);
        using var game = table.Facade;
        var anthem = table.In(table.Alice, ZoneType.Hand, card);
        GameSnapshot? saved = null;
        table.Observe = offer =>
        {
            if (!IsTypeChoice(offer)) return;
            Assert.Null(saved);
            Assert.Equal(ZoneType.Stack, anthem.Zone);
            saved = game.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(anthem)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        CheckBonus(game, "Bear", card);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var type in new[] { "Bear", "Elf" })
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position(card).Facade,
                f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            using var timeout = new CancellationTokenSource(HangGuard.Bound);
            PromptDto offer;
            do { offer = await prompts.Reader.ReadAsync(timeout.Token); } while (!IsTypeChoice(offer));
            await restored.SubmitAsync(new ChoiceCommand(offer.ChoiceView!.Kind,
                [offer.ChoiceOptions!.Single(o => o.Label == type).Id]) { PlayerId = offer.PlayerId })
                .WaitAsync(HangGuard.Bound);
            CheckBonus(restored, type, card);
        }
        CheckBonus(game, "Bear", card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConcessionDuringTheTypeChoiceOnlyRemovesTheDepartingPlayersObjects(bool chooserLeaves)
    {
        var table = Position();
        using var game = table.Facade;
        var departing = chooserLeaves ? table.Alice : table.Carol;
        var anthem = (Permanent)table.In(table.Alice, ZoneType.Hand, "Shared Triumph");
        var witness = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var departingPermanent = (Permanent)table.In(departing, ZoneType.Battlefield, chooserLeaves ? "Plains" : "Grizzly Bears");
        Task? departure = null;
        table.CancelPrompt = offer =>
        {
            if (departure is not null || !IsTypeChoice(offer)) return false;
            departure = game.ConcedeAsync(departing.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(anthem)));
        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.False(departing.IsInGame);
        Assert.False(departingPermanent.IsPresentOnBattlefield);
        Assert.Equal(!chooserLeaves, anthem.IsPresentOnBattlefield);
        Assert.Equal(chooserLeaves ? 2 : 3, witness.GetEffectiveToughness());
        if (!chooserLeaves) CheckBonus(game, "Bear");
    }

    private static LiveTable Position(string card = "Shared Triumph")
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(61412));
        var table = LiveTable.Create(new Seat(Hand: [card], Battlefield: ["Plains", "Plains", "Plains", "Grizzly Bears", "Llanowar Elves"]),
            new Seat(Battlefield: ["Grizzly Bears", "Llanowar Elves"]), new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        table.KeepOpeningHands = true;
        table.PreferNames.Add("Bear");
        return table;
    }

    private static bool IsTypeChoice(PromptDto offer) =>
        offer.Label?.Contains("choose a creature type", StringComparison.Ordinal) == true;

    private static void CheckBonus(GameFacade game, string type, string name = "Shared Triumph")
    {
        var anthem = Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == name);
        Assert.Equal(type, CreatureTypes.ChosenFor(anthem));
        foreach (var observer in game.Seats)
        {
            var visible = game.GetStateFor(observer.Id)!.Players.SelectMany(player => player.Battlefield.Cards)
                .Single(card => card.InstanceId == anthem.InstanceId);
            Assert.Equal(type, visible.ChosenCreatureType);
        }
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            // Shared Triumph reaches everybody's creatures, Patchwork Banner only its controller's.
            var reached = player == game.Alice || name == "Shared Triumph";
            var bears = (Permanent)player.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");
            var elves = (Permanent)player.Zones.Battlefield.CardsView.Single(card => card.Name == "Llanowar Elves");
            Assert.Equal(reached && type == "Bear" ? 3 : 2, bears.GetEffectiveToughness());
            Assert.Equal(reached && type == "Elf" ? 2 : 1, elves.GetEffectiveToughness());
        }
    }
}
