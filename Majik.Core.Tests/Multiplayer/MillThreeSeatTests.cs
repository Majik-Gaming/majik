using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class MillThreeSeatTests
{
    public enum Event { Entry, OtherEntry, Death, Draw, Discard, Cast, BeginCombat, Attack, Hit, SpacecraftAttack }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Altar of the Brood", 1, OpponentWordings.EachOpponent, Event.OtherEntry, 0, 1, 1)]
    [ThreeSeatCase("Eye Collector", 2, OpponentWordings.EachPlayer, Event.Hit, 1, 1, 1)]
    [ThreeSeatCase("Koma's Faithful", 2, OpponentWordings.EachPlayer, Event.Death, 3, 3, 3)]
    [ThreeSeatCase("Memory Erosion", 1, OpponentWordings.AnOpponent, Event.Cast, 0, 0, 2)]
    [ThreeSeatCase("Mindscour Dragon", 2, OpponentWordings.AnOpponent, Event.Hit, 0, 0, 4)]
    [ThreeSeatCase("Mindwrack Harpy", 2, OpponentWordings.EachPlayer, Event.BeginCombat, 3, 3, 3)]
    [ThreeSeatCase("Mystic Redaction", 2, OpponentWordings.EachOpponent, Event.Discard, 0, 2, 2)]
    [ThreeSeatCase("Nemesis of Reason", 1, OpponentWordings.DefendingPlayer, Event.Attack, 0, 0, 10)]
    [ThreeSeatCase("Nimana Skydancer", 3, OpponentWordings.TargetOpponent, Event.Entry, 0, 0, 2)]
    [ThreeSeatCase("Psychic Corrosion", 1, OpponentWordings.EachOpponent, Event.Draw, 0, 2, 2)]
    [ThreeSeatCase("Returned Reveler", 1, OpponentWordings.EachPlayer, Event.Death, 3, 3, 3)]
    [ThreeSeatCase("Sibsig Host", 1, OpponentWordings.EachPlayer, Event.Entry, 3, 3, 3)]
    [ThreeSeatCase("Specimen Freighter", 4, OpponentWordings.DefendingPlayer, Event.SpacecraftAttack, 0, 0, 4)]
    [ThreeSeatCase("Sphinx Mindbreaker", 2, OpponentWordings.EachOpponent, Event.Entry, 0, 10, 10)]
    [ThreeSeatCase("Teferi's Tutelage", 2, OpponentWordings.TargetOpponent, Event.Draw, 0, 0, 2)]
    public async Task ThePrintedEventMillsTheNamedSeats(string name, Event at, int alice, int bob, int carol)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 16).ToArray());
        using var game = new TestGame(deck, deck, deck);
        var events = game.Record<KeywordActionEvent>();
        var you = game.Alice;
        var third = game.Carol;
        if (bob == 0 && carol > 0) game.Script(you).QueueTargets([third]);
        if (at == Event.Entry)
            await game.EnterAsync(you, name);
        else
        {
            var source = (Permanent)game.Place(you, name);
            switch (at)
            {
                case Event.OtherEntry:
                    await game.EnterAsync(you, "Ornithopter");
                    break;
                case Event.Death:
                    game.Leave(source, ZoneType.Graveyard);
                    break;
                case Event.Draw:
                    using (game.Game.EnterScope()) Fx.DrawCardsForTests(you, 1);
                    break;
                case Event.Discard:
                    Fx.DiscardCard(third, game.Place(third, "Forest", ZoneType.Hand), wasCost: false);
                    await game.ResolveAsync();
                    Assert.DoesNotContain(events, item => item.Action == KeywordActionFamilies.Mill);
                    Fx.DiscardCard(you, game.Place(you, "Forest", ZoneType.Hand), wasCost: false);
                    break;
                case Event.Cast:
                    game.SetTurn(third, StepStateType.PreCombatMain);
                    var spell = game.Place(third, "Ornithopter", ZoneType.Hand);
                    Assert.True(await game.CastAsync(third, spell));
                    break;
                case Event.BeginCombat:
                    await game.BeginStepAsync(StepStateType.BeginningOfCombat);
                    break;
                case Event.SpacecraftAttack:
                case Event.Attack:
                case Event.Hit:
                    if (at == Event.SpacecraftAttack) source.Counters.Add(CounterType.Charge, 9);
                    source.ClearSummoningSickness();
                    game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, third)]));
                    await game.RunTurnAsync(you);
                    break;
            }
        }
        await game.ResolveAsync();

        Assert.Equal(new[] { alice, bob, carol }, game.Players.Select(seat =>
            events.Where(item => item.Action == KeywordActionFamilies.Mill && item.Player == seat).Sum(item => item.Objects.Count)));
        if (name is "Nimana Skydancer" or "Teferi's Tutelage")
        {
            var request = Assert.Single(game.Script(you).TargetRequestsSeen);
            Assert.DoesNotContain(you, request.LegalCandidates);
            Assert.Contains(third, request.LegalCandidates);
        }
    }
}
