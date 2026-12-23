using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 603.5 — a triggered "you may" that comes back carries
/// <see cref="YesNoViewDto.AbilityKey"/>, so a client can offer "always choose
/// this". The key names one ability of one card name; questions whose answer
/// needs another choice or means something new each time carry none.
/// </summary>
public class AbilityKeyPromptInAGameTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Alice casts <paramref name="casts"/> in order, each once her stack is empty, with
    /// <paramref name="permanents"/> on her side and enough basic lands, and answers yes to every
    /// question. A spell that targets takes <c>Target</c> (a card of hers), else Bob. Returns the
    /// yes/no views in the order asked.</summary>
    private static async Task<List<YesNoViewDto>> Play(
        string[] permanents, (string Card, int Mana, string? Target)[] casts, CardSubtype land = CardSubtype.Mountain, int lands = 1)
    {
        List<ICard> Deck(IEnumerable<string> real) => Enumerable.Range(0, 20).Select(_ => (ICard)new Land("Wastes"))
            .Concat(real.Select(n => DeckCardShellBuilder.Build(Repo.GetByName(n)!))).ToList();
        var f = GameFacade.Create("Alice", "Bob", Deck(permanents.Concat(casts.Select(c => c.Card))), Deck([]), cardRepo: Repo);
        Card Own(string name) => (Card)f.Alice.Zones.Library.GetCards().First(c => c.Name == name);
        foreach (var name in permanents) f.Place(f.Alice, Own(name), ZoneType.Battlefield);
        var spells = casts.Select(c =>
        {
            var card = Own(c.Card);
            f.Place(f.Alice, card, ZoneType.Hand);
            return card;
        }).ToList();
        for (var i = 0; i < lands; i++)
        {
            var basic = new Land(land.ToString(), supertypes: [CardSupertype.Basic], subtypes: [land]);
            basic.SetOwner(f.Alice);
            basic.ChangeController(f.Alice);
            OracleManaBinder.BindBasicLandMana(basic, f.Alice);
            f.Place(f.Alice, basic, ZoneType.Battlefield);
        }

        var views = new List<YesNoViewDto>();
        var next = 0;
        var refused = new List<string>();
        var seen = new List<string>();
        using var sub = f.SubscribePrompts(p =>
        {
            lock (seen) seen.Add($"{(p.PlayerId == f.Alice.Id ? 'A' : 'B')}:{string.Join('/', p.ExpectedKinds)}:{p.Label}");
            GameCommand? answer = null;
            if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(Keep: true);
            else if (p.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
                answer = new OrderTriggersCommand(p.TriggerOptions!.Select(t => t.TriggerId).ToList());
            else if (p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                answer = new ChooseTargetsCommand([casts[Math.Max(next - 1, 0)].Target is { } wanted
                    && p.Candidates?.FirstOrDefault(c => c.Name == wanted) is { } found
                        ? found.InstanceId
                        : p.PlayerCandidates?.FirstOrDefault(c => c.Id == f.Bob.Id)?.Id ?? p.Candidates![0].InstanceId]);
            else if (p.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                answer = new ChooseManaCommand(f.Alice.Zones.Battlefield.GetCards().OfType<Land>()
                    .Where(l => !l.IsTapped).Take(casts[next - 1].Mana).Select(l => l.InstanceId).ToList());
            else if (p.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand))) answer = new ChooseLibraryPickCommand(null);
            else if (CleanupDiscardAnswer.For(p) is { } discard) answer = discard;
            else if (p.YesNoView is { } view)
            {
                lock (views) views.Add(view);
                answer = new ChooseYesNoCommand(true);
            }
            else if (p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                if (next < spells.Count && p.PlayerId == f.Alice.Id
                    // The next spell waits until the one before it has arrived and asked.
                    && (next == 0 || (casts[next].Target is { } aimed && views.Count >= next
                        && f.Alice.Zones.Battlefield.GetCards().Any(c => c.Name == aimed)))
                    && p.LegalActions?.CastableCardIds.Contains(spells[next].InstanceId) == true)
                    answer = new CastSpellCommand(spells[next++].InstanceId, [], null, null);
                else answer = new PassPriorityCommand();
            }
            else if (p.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))) answer = new DeclareAttackersCommand([]);
            else if (p.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))) answer = new DeclareBlockersCommand([]);
            if (answer == null) return;
            var sent = answer with { PlayerId = p.PlayerId };
            _ = f.SubmitAsync(sent).ContinueWith(r =>
            {
                lock (refused) refused.Add(r.Exception!.InnerException!.Message);
            }, TaskContinuationOptions.OnlyOnFaulted);
        });
        await f.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1));
        (await Task.WhenAny(f.FullGameTask!, Task.Delay(HangGuard.Bound))).Should().BeSameAs(f.FullGameTask,
            string.Join(" | ", seen.TakeLast(6)) + " / refused " + string.Join("; ", refused));
        await f.FullGameTask!;
        refused.Should().BeEmpty();
        next.Should().Be(spells.Count, "every scripted spell was cast");
        return views;
    }

    [Fact]
    public async Task CopiesOfACard_ShareTheKey_AndAnotherCardHasItsOwn()
    {
        var views = await Play(["Kor Firewalker", "Kor Firewalker", "Dragon's Claw"], [("Lightning Bolt", 1, null)]);

        views.Should().HaveCount(3, "each permanent's ability asks");
        var firewalkers = views.Where(v => v.SourceCardName == "Kor Firewalker").Select(v => v.AbilityKey).ToList();
        var claw = views.Single(v => v.SourceCardName == "Dragon's Claw").AbilityKey;
        firewalkers.Should().HaveCount(2).And.OnlyContain(k => k != null);
        firewalkers.Distinct().Should().ContainSingle();
        claw.Should().NotBeNull().And.NotBe(firewalkers[0]);
    }

    [Fact]
    public async Task ASearchHasNoKey_AndTheSameCardsDrawDoes()
    {
        var views = await Play([], [("Solemn Simulacrum", 4, null), ("Lightning Bolt", 1, "Solemn Simulacrum")], lands: 5);

        views.Should().HaveCount(2);
        views[0].Question.Should().Contain("search your library");
        views[0].AbilityKey.Should().BeNull("a card is picked after a yes");
        views[1].Question.Should().Contain("draw a card");
        views[1].AbilityKey.Should().NotBeNull();
    }

    [Fact]
    public async Task ATriggerWithATarget_HasNoKey()
    {
        var views = await Play(["Dragon's Claw"], [("Leonin Relic-Warder", 2, "Dragon's Claw")], CardSubtype.Plains, lands: 2);

        views.Should().ContainSingle().Which.AbilityKey.Should().BeNull("the target is another one each time");
    }
}
