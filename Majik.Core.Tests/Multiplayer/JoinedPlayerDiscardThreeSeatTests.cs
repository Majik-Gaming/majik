using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class JoinedPlayerDiscardThreeSeatTests
{
    private enum Play { Spell, Entry, Activation, Hit, Untap, Suspend }
    private enum Players { All, Opponents, Target }

    private sealed record Case(Play Play, Players Players, int Count, string? Mana = null);

    private static readonly Dictionary<string, Case> Cases = new(StringComparer.Ordinal)
    {
        ["Arbiter of Woe"] = new(Play.Entry, Players.Opponents, 1),
        ["Bad Deal"] = new(Play.Spell, Players.Opponents, 2, "4BB"),
        ["Basilica Bell-Haunt"] = new(Play.Entry, Players.Opponents, 1),
        ["Demogorgon's Clutches"] = new(Play.Spell, Players.Target, 2, "2B"),
        ["Dragon Mage"] = new(Play.Hit, Players.All, 3),
        ["Lore Broker"] = new(Play.Activation, Players.All, 1),
        ["Magus of the Wheel"] = new(Play.Activation, Players.All, 3, "1R"),
        ["Mind Drain"] = new(Play.Spell, Players.Target, 2, "2B"),
        ["Mindculling"] = new(Play.Spell, Players.Target, 2, "5U"),
        ["Noggle Ransacker"] = new(Play.Entry, Players.All, 1),
        ["Psychic Symbiont"] = new(Play.Entry, Players.Target, 1),
        ["Purge the Profane"] = new(Play.Spell, Players.Target, 2, "2WB"),
        ["Rakshasa's Secret"] = new(Play.Spell, Players.Target, 2, "2B"),
        ["Siren of the Silent Song"] = new(Play.Untap, Players.Opponents, 1),
        ["Stupor"] = new(Play.Spell, Players.Target, 2, "2B"),
        ["Tendrils of Despair"] = new(Play.Spell, Players.Target, 2, "B"),
        ["Urza's Guilt"] = new(Play.Spell, Players.All, 3, "2UB"),
        ["Vicious Rumors"] = new(Play.Spell, Players.Opponents, 1, "B"),
        ["Wheel of Fate"] = new(Play.Suspend, Players.All, 3, "1R"),
    };

    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Lines() =>
        from name in Cases.Keys
        from line in OpponentWording.Lines(EmbeddedCardRepository.Shared.GetByName(name)!)
        select (name, line.Number, line.Wordings);

    [Theory]
    [ThreeSeatPrintedLines(nameof(Lines))]
    public async Task DiscardReachesThePrintedSeats(string name, int number)
    {
        Assert.Contains(OpponentWording.Lines(EmbeddedCardRepository.Shared.GetByName(name)!), line => line.Number == number);
        var test = Cases[name];
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 20)]);
        using var game = new TestGame(seat, seat, seat);
        var you = game.Alice;
        var third = game.Carol!;
        var originals = game.Players.ToDictionary(player => player,
            player => Enumerable.Range(0, 3).Select(_ => game.Place(player, "Forest", ZoneType.Hand)).ToArray());
        var discards = game.Record<DiscardedEvent>();
        var script = game.Script(you);
        if (test.Players == Players.Target && test.Play == Play.Entry) script.QueueTargets([third]);
        if (test.Mana is { } mana) game.AddMana(you, mana);

        switch (test.Play)
        {
            case Play.Spell:
                if (name == "Tendrils of Despair")
                    script.QueueFromBattlefield(game.Place(you, "Grizzly Bears"));
                var spell = game.Place(you, name, ZoneType.Hand);
                Assert.True(await game.CastAsync(you, spell, test.Players == Players.Target ? [third] : []));
                break;
            case Play.Entry:
                await game.EnterAsync(you, name);
                break;
            case Play.Activation:
                var permanent = (Permanent)game.Place(you, name);
                permanent.ClearSummoningSickness();
                Assert.True(await game.ActivateAsync(you, Assert.Single(permanent.Abilities.OfType<IActivatedAbility>())));
                break;
            case Play.Hit:
                var attacker = (Permanent)game.Place(you, name);
                attacker.ClearSummoningSickness();
                script.QueueAttackers(new CombatPlan([new(attacker, third)]));
                await game.RunTurnAsync(you);
                break;
            case Play.Untap:
                ((Permanent)game.Place(you, name)).Tap();
                await game.RunTurnAsync(you);
                break;
            case Play.Suspend:
                var wheel = game.Place(you, name, ZoneType.Hand);
                var cost = PrintedCastCosts.Suspend(wheel);
                Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(wheel, [], AlternativeCost: cost)));
                script.QueueYesNo(true);
                for (var upkeep = 0; upkeep < cost!.TimeCounters; upkeep++)
                {
                    game.SetTurn(you, StepStateType.Untap, upkeep + 2);
                    await game.BeginStepAsync(StepStateType.Upkeep);
                }
                break;
        }
        await game.ResolveAsync();

        if (test.Players == Players.Target)
        {
            var legal = Assert.Single(script.TargetRequestsSeen).LegalCandidates;
            Assert.Equal(new object[] { game.Bob, third }, legal);
        }
        foreach (var player in game.Players)
        {
            var count = test.Players == Players.All || test.Players == Players.Opponents && player != you || player == third
                ? test.Count : 0;
            var picked = discards.Where(discard => discard.Player == player);
            if (test.Play == Play.Hit) picked = picked.Where(discard => originals[player].Contains(discard.Card));
            Assert.Equal(count, picked.Count());
        }
    }
}
