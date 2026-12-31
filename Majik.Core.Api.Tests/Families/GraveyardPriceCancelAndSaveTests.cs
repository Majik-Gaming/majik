using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 734.1. A cast from the graveyard for a printed price is taken back whole, and saved, at every prompt before it is paid.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("a cast taken back, and a game saved, at every prompt of the payment")]
public sealed class GraveyardPriceCancelAndSaveTests
{
    // name, hand, battlefield, other cards in the graveyard
    public static TheoryData<string, string[], string[], string[]> Positions() => new()
    {
        { "Flame Jab", ["Forest", "Island", "Opt"], ["Mountain", "Mountain"], [] },
        { "Radical Idea", ["Forest", "Opt", "Basking Rootwalla"], ["Island", "Island"], [] },
        { "Demonic Embrace", ["Forest", "Opt"], ["Swamp", "Swamp", "Swamp", "Grizzly Bears", "Hill Giant"], [] },
        { "Scourge of Nel Toth", [], ["Swamp", "Swamp", "Grizzly Bears", "Hill Giant", "Llanowar Elves"], [] },
        { "Helbrute", ["Forest"], ["Swamp", "Mountain", "Mountain", "Mountain", "Mountain"], ["Grizzly Bears", "Hill Giant", "Opt"] },
        { "Tizerus Charger", [], ["Swamp", "Swamp", "Swamp", "Swamp", "Swamp"], ["Opt", "Opt", "Forest", "Forest", "Island", "Island", "Hill Giant"] },
    };

    private static LiveTable Position(string name, string[] hand, string[] battlefield, string[] graveyard, int seats = 2)
    {
        var alice = new Seat(Hand: hand, Battlefield: battlefield, Graveyard: [name, .. graveyard]);
        return seats == 2 ? LiveTable.Create(alice, new Seat(Hand: ["Opt"]))
            : LiveTable.Create(alice, new Seat(Hand: ["Opt"]), new Seat(), new Seat());
    }

    [Theory, MemberData(nameof(Positions))]
    public async Task ACastTakenBackAtAnyPromptLeavesNothingBehind(string name, string[] hand, string[] battlefield, string[] graveyard)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7579));
            var table = Position(name, hand, battlefield, graveyard, seats);
            table.KeepOpeningHands = true;
            using var live = table.Facade;
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
            await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(7579));
            var card = live.Alice.Zones.Graveyard.GetCards().Single(c => c.Name == name);
            var prompt = await Next(prompts);
            while (Offer(prompt, card) is null)
                prompt = await Submit(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
            var way = Offer(prompt, card)!.Id;
            var (before, offers) = (Position(live), Offers(prompt));

            var cancelled = 0;
            for (var cast = false; !cast;)
            {
                prompt = await Submit(live, prompts, prompt, new CastSpellCommand(card.InstanceId, [], null, null, CastOptionId: way));
                for (var seen = 0; seen < cancelled && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)); seen++)
                    prompt = await Submit(live, prompts, prompt, Answer(live, prompt));
                cast = !prompt.ExpectedKinds.Contains(nameof(CancelCastCommand));
                if (cast) break;
                prompt = await Submit(live, prompts, prompt, new CancelCastCommand());
                cancelled++;
                Assert.Equal(before, Position(live));
                Assert.Equal(offers, Offers(prompt));
                Assert.True(cancelled < 20, "the cast is never finished");
            }

            Assert.True(cancelled > 0);
            Assert.Equal(ZoneType.Stack, card.Zone);
            Assert.Empty(table.Problems);
        }
    }

    [Theory, MemberData(nameof(Positions))]
    public async Task AGameSavedAtAnyPromptOfThePaymentGoesOnTheSame(string name, string[] hand, string[] battlefield, string[] graveyard)
    {
        GameFacade Fresh()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7579));
            var t = Position(name, hand, battlefield, graveyard);
            t.KeepOpeningHands = true;
            return t.Facade;
        }
        using var live = Fresh();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(7579));
        var card = live.Alice.Zones.Graveyard.GetCards().Single(c => c.Name == name);
        var prompt = await Next(prompts);
        while (Offer(prompt, card) is null)
            prompt = await Submit(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Submit(live, prompts, prompt, new CastSpellCommand(card.InstanceId, [], null, null, CastOptionId: Offer(prompt, card)!.Id));
        var saves = new List<(GameSnapshot Save, string State, string Asked)>();
        for (var i = 0; i < 20; i++)
        {
            saves.Add((JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!, Finger(live), Asked(prompt)));
            if (live.LiveStack.IsEmpty && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            prompt = await Submit(live, prompts, prompt, Answer(live, prompt));
        }
        var end = Finger(live);
        Assert.True(saves.Count > 2);
        foreach (var (save, state, asked) in saves)
        {
            var again = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(save, Fresh, f => f.SubscribePrompts(p => again.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(again);
            while (again.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(asked, Asked(restored));
            Assert.Equal(state, Finger(replay));
            for (var i = 0; i < 20 && !(replay.LiveStack.IsEmpty && restored.ExpectedKinds.Contains(nameof(PassPriorityCommand))); i++)
                restored = await Submit(replay, again, restored, Answer(replay, restored));
            Assert.Equal(end, Finger(replay));
        }
    }

    // What the players have where, and what still waits.
    private static string Position(GameFacade f) => string.Join("\n", f.Seats.Select(p => $"{p.LifeTotal}|{p.ManaPool}|"
        + string.Join(";", new[] { p.Zones.Hand, p.Zones.Graveyard, (IZone)p.Zones.Battlefield, p.Zones.Exile }.Select(zone =>
            string.Join(",", zone.GetCards().Select(c => c.Name + (c is Permanent { IsTapped: true } ? "*" : "") + ((Card)c).ZoneChangeCount))))))
        + "|" + f.LiveStack.Count + "|" + f.Triggers.PendingCount;

    private static string Finger(GameFacade f) => StateFingerprint.Of(f.Seats, f.LiveStack, f.Triggers.PendingCount, includeStackIdentity: true);
    private static string Asked(PromptDto p) => string.Join("/", p.ExpectedKinds) + p.Label + string.Join(",", p.Candidates?.Select(c => c.InstanceId) ?? []);
    private static CastOptionDto? Offer(PromptDto p, ICard card) => p.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId);
    private static string Offers(PromptDto p) => string.Join("\n", p.LegalActions?.CastOptions?.Select(o => o.Id + o.Label + o.ManaCost + o.CardInstanceId) ?? []);

    private static GameCommand Answer(GameFacade live, PromptDto p)
    {
        var kinds = p.ExpectedKinds;
        if (kinds.Contains(nameof(ChooseTargetsCommand)))
            return new ChooseTargetsCommand([(p.PlayerCandidates?.LastOrDefault()?.Id ?? p.Candidates!.First().InstanceId)]);
        if (kinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
        if (kinds.Contains(nameof(ChooseYesNoCommand))) return new ChooseYesNoCommand(true);
        if (kinds.Contains(nameof(ChoiceCommand)))
        {
            var v = p.ChoiceView!;
            if (v.Kind == "YesNo") return new ChoiceCommand(v.Kind, [], YesNo: true);
            var ids = p.ChoiceOptions?.Select(o => o.Id) ?? p.Candidates!.Select(c => c.InstanceId);
            return new ChoiceCommand(v.Kind, [.. ids.Take(Math.Max(1, v.Min))]);
        }
        return SnapshotReplayTests.NextCommand(live, p);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    private static async Task<PromptDto> Submit(GameFacade f, Channel<PromptDto> q, PromptDto p, GameCommand c)
    {
        await f.SubmitAsync(c with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(q);
    }
}
