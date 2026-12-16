using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// CR 400.2, 400.7, 608.2h, 708.5 — a card everyone has seen does something that outlasts it (a trigger, a
/// delayed trigger, an effect, a shield, a link to what it exiled) and is then shuffled into its owner's
/// library, from where one card goes on: whether that is the same card is in no field of a seat's fork. Where
/// the seat sees a card of that print again, there is no fork, whichever card it is.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatForkHistoryTests
{
    public enum Goes { Nowhere, ToHand, FaceDown, ToExileFaceDown, UnderACourier, OntoTheBattlefield, IntoTheGraveyard }

    private static readonly Dictionary<string, (string Card, Func<TestGame, Permanent, Task> Act)> Acts = new()
    {
        ["nothing"] = ("Wurmcoil Engine", (_, _) => Task.CompletedTask),
        ["a waiting trigger"] = ("Wurmcoil Engine", (game, it) => { game.Leave(it, ZoneType.Graveyard); return Task.CompletedTask; }),
        ["a trigger on the stack"] = ("Wurmcoil Engine", (game, it) =>
        {
            game.Leave(it, ZoneType.Graveyard);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
            return Task.CompletedTask;
        }),
        ["a delayed trigger"] = ("Flickerwisp", (game, _) =>
        {
            game.Script(game.Bob).QueueTargets([Bears(game)]);
            return game.ResolveAsync();
        }),
        ["an effect on another permanent"] = ("Kessig Wolf Run", async (game, it) =>
        {
            game.AddMana(game.Bob, "RG2");
            game.Script(game.Bob).QueueX(2);
            var pump = it.Abilities.OfType<ActivatedAbility>().Last();
            Assert.True(await game.ActivateAsync(game.Bob, pump, Bears(game)));
            await game.ResolveAsync();
        }),
        ["an activated ability on the stack"] = ("Kessig Wolf Run", async (game, it) =>
        {
            game.AddMana(game.Bob, "RG2");
            game.Script(game.Bob).QueueX(2);
            var pump = it.Abilities.OfType<ActivatedAbility>().Last();
            Assert.True(await game.ActivateAsync(game.Bob, pump, Bears(game)));
        }),
        ["a regeneration shield"] = ("River Boa", async (game, it) =>
        {
            game.AddMana(game.Bob, "G");
            Assert.True(await game.ActivateAsync(game.Bob, it.Abilities.OfType<ActivatedAbility>().Last()));
            await game.ResolveAsync();
        }),
        ["a link to what it exiled"] = ("Oblivion Ring", (game, _) =>
        {
            game.Script(game.Bob).QueueTargets([Bears(game)]);
            return game.ResolveAsync();
        }),
        ["a change of control"] = ("Zealous Conscripts", (game, _) =>
        {
            game.Script(game.Bob).QueueTargets([Bears(game)]);
            return game.ResolveAsync();
        }),
        ["a sacrifice for an effect on all"] = ("Selfless Spirit", async (game, it) =>
        {
            game.Place(game.Bob, "Grizzly Bears");
            Assert.True(await game.ActivateAsync(game.Bob, it.Abilities.OfType<ActivatedAbility>().Last()));
            await game.ResolveAsync();
        }),
        ["attachments and counters"] = ("Wurmcoil Engine", (game, it) =>
        {
            ((Permanent)game.Place(game.Alice, "Bonesplitter")).AttachTo(it);
            it.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 2);
            it.Tap();
            return Task.CompletedTask;
        }),
        ["an attack"] = ("Goblin Guide", (game, it) =>
        {
            game.Game.BeginCombat(game.Bob).DeclareAttackers([new((Creature)it, game.Alice)]);
            game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)it, game.Alice));
            return Task.CompletedTask;
        }),
        ["damage it dealt"] = ("Sengir Vampire", (game, it) =>
        {
            DamageFunnel.Deal(Bears(game), 1, it);
            return Task.CompletedTask;
        }),
        ["a named card"] = ("Meddling Mage", (game, _) => game.ResolveAsync()),
    };

    public static TheoryData<string, Goes, int> Cases()
    {
        var cases = new TheoryData<string, Goes, int>();
        foreach (var act in Acts.Keys)
        foreach (var goes in Enum.GetValues<Goes>())
        {
            cases.Add(act, goes, 0);
            cases.Add(act, goes, 1);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task WhichCardItIsNowIsNotInTheFork(string act, Goes goes, int viewer)
    {
        var (name, effect) = Acts[act];
        // A card the viewer sees now has the same print in every world: which of two of them it is, is hidden.
        var seen = goes is Goes.OntoTheBattlefield or Goes.IntoTheGraveyard || viewer == 1 && goes is not (Goes.Nowhere or Goes.UnderACourier);
        var first = await Read(0);
        for (var place = 1; place < (seen ? 2 : 4); place++) AssertSame(first, await Read(place), $"place {place}");

        async Task<string> Read(int place)
        {
            using var ids = SeatForkNoninterferenceTests.SameIds();
            using var game = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: [name, name, "Forest"]));
            game.Place(game.Alice, "Grizzly Bears");
            game.SetTurn(game.Bob);
            using var scope = game.Game.EnterScope();
            var zones = game.Services.Zones;
            var it = (Permanent)game.Bob.Zones.Library.CardsView[0];
            zones.MoveCard(it, ZoneType.Library, ZoneType.Battlefield, game.Bob);
            it.HasSummoningSickness = false;
            await effect(game, it);
            zones.MoveCard(it, it.Zone, ZoneType.Library);

            var library = game.Bob.Zones.Library.CardsView.ToList();
            var at = library.IndexOf(it);
            Assert.Equal(3, library.Count);
            // The other one of that name goes first, or last, wherever this one goes.
            var rest = Enumerable.Range(0, 3).Where(i => i != at).OrderBy(i => library[i].Name == name ? 0 : 1).ToList();
            rest.Insert(Math.Min(place, 2), at);
            if (place == 3) rest.Reverse(0, 2);
            SeatForkNoninterferenceTests.Reorder(game.Bob, [.. rest]);
            var next = game.Bob.Zones.Library.CardsView[0];
            switch (goes)
            {
                case Goes.ToHand: zones.MoveCard(next, ZoneType.Library, ZoneType.Hand, game.Bob); break;
                case Goes.FaceDown: ManifestEffect.Resolve(game.Bob, zones); break;
                case Goes.ToExileFaceDown: zones.ExileFaceDown(next, ZoneType.Library, [game.Bob], game.Bob); break;
                case Goes.UnderACourier:
                    // CR 406.3, 607.2a. Neither player may look at it, and it is linked to the Courier.
                    var courier = (Creature)game.Place(game.Bob, "Bomat Courier");
                    game.Services.EventBus.Publish(new CreatureAttacksEvent(courier, game.Alice));
                    while (game.Services.Triggers.PendingCount > 0 || game.Services.Stack.Count > 0) await game.ResolveAsync();
                    Assert.Equal(ZoneType.Exile, next.Zone);
                    break;
                case Goes.OntoTheBattlefield: zones.MoveCard(next, ZoneType.Library, ZoneType.Battlefield, game.Bob); break;
                case Goes.IntoTheGraveyard: zones.MoveCard(next, ZoneType.Library, ZoneType.Graveyard, game.Bob); break;
            }
            var text = SeatForkNoninterferenceTests.ReadForkOrRefusal(game, viewer, out var refusal);
            Assert.Equal(seen ? SeatForkRefusal.ReturnedCard : SeatForkRefusal.None, refusal);
            // CR 608.2h — and once the next turn has begun, when what nothing refers to any more is forgotten.
            game.Game.ForgetUnreferencedObjects();
            game.SetTurn(game.Alice, turn: 2);
            return text + "\n=== next turn" + SeatForkNoninterferenceTests.ReadForkOrRefusal(game, viewer, out _);
        }
    }

    private static Permanent Bears(TestGame game) =>
        game.Players.SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Permanent>().First(c => c.Name == "Grizzly Bears");

    private static void AssertSame(string one, string other, string what) => SeatForkNoninterferenceTests.AssertSame(one, other, what);
}
