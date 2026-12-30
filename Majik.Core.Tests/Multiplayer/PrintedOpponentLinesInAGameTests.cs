using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed partial class PrintedOpponentLinesInAGameTests
{
    [GeneratedRegex(@"^(?<entry>When this creature enters, )?[Tt]arget opponent reveals their hand\. You choose (?:a|an) (?<quality>nonland|artifact|instant or sorcery|artifact, instant, or sorcery) card from it(?<end>\. That player discards that card| and exile that card)\.$")]
    private static partial Regex RevealsHand();

    [GeneratedRegex(@"^(?<event>When this creature (?:enters|dies)|Whenever this creature attacks|Whenever .+ or another nontoken historic permanent you control enters), (?<condition>if an opponent lost life this turn, )?(?:(?<who>target opponent|each opponent) loses|(?:it|.+?) deals) (?<loss>\d+) (?:life|damage to each opponent) and you gain (?<gain>\d+) life\.$")]
    private static partial Regex DrainsLife();

    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Reveals() => Read(RevealsHand());
    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Drains() => Read(DrainsLife());
    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> EndStepCounters() => Read(CountersAfterLoss());
    public static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> OtherGroups() => Read(OpponentGroups());

    [GeneratedRegex(@"^At the beginning of your end step, if an opponent lost life this turn, put a \+1/\+1 counter on (?<who>this creature|target [A-Z][a-z]+ you control)(?<draw> and draw a card)?\.$")]
    private static partial Regex CountersAfterLoss();

    [GeneratedRegex(@"^(?:(?<tap>Tap all creatures your opponents control\. Creatures you control gain lifelink until end of turn)|When .+ enters, (?:(?<if>if an opponent lost life this turn, ))?(?:(?<discard>each opponent discards a card)|(?<graveyards>exile each opponent's graveyard\. Create a Lander token))|(?<damage>Whenever a player discards one or more cards, .+ deals 1 damage to each opponent))\.$")]
    private static partial Regex OpponentGroups();

    private static IEnumerable<(string Card, int Number, OpponentWordings Wordings)> Read(Regex shape) =>
        from name in GeneratedCardInventory.Names
        let card = EmbeddedCardRepository.Shared.GetByName(name)!
        from line in PrintedLines.Of(card)
        where line.Number > 0 && !line.IsModal && shape.IsMatch(line.Text)
        select (name, line.Number, OpponentWording.Of(line.Text));

    [Theory]
    [ThreeSeatPrintedLines(nameof(Reveals))]
    public async Task TheCardComesFromTheChosenOpponentsHand(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = RevealsHand().Match(PrintedLines.Of(card).Single(line => line.Number == number).Text);
        var (wanted, eligible, unwanted) = words.Groups["quality"].Value switch
        {
            "artifact" => ("Sol Ring", "Mind Stone", "Opt"),
            "instant or sorcery" => ("Opt", "Divination", "Sol Ring"),
            "artifact, instant, or sorcery" => ("Opt", "Sol Ring", "Grizzly Bears"),
            "nonland" => ("Grizzly Bears", "Opt", "Forest"),
            _ => throw new InvalidOperationException(words.Value),
        };
        using var game = new TestGame(carol: new());
        var (caster, other, target) = (game.Alice, game.Bob, game.Carol);
        var pick = game.Place(target, wanted, ZoneType.Hand);
        var keep = game.Place(target, eligible, ZoneType.Hand);
        var bad = game.Place(target, unwanted, ZoneType.Hand);
        var decoy = game.Place(other, wanted, ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(caster);
        script.QueueTargets([target]);
        // A different optional target on the spell has no bearing on which opponent shows their hand.
        script.OtherTargets = request => request.MinTargets == 0 ? [] : throw new InvalidOperationException(request.Description);
        script.QueueFromRevealed((shown, allowed) =>
        {
            Assert.Equal(new[] { pick, keep, bad }.OrderBy(card => card.InstanceId), shown.OrderBy(card => card.InstanceId));
            Assert.Equal(new[] { pick, keep }.OrderBy(card => card.InstanceId), allowed.OrderBy(card => card.InstanceId));
            return pick;
        });

        if (words.Groups["entry"].Success) await game.EnterAsync(caster, name);
        else
        {
            game.AddMana(caster, card.ManaCost!);
            Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand)));
        }
        await game.ResolveAsync();

        var request = script.TargetRequestsSeen[0];
        Assert.Equal(new object[] { other, target }, request.LegalCandidates);
        Assert.DoesNotContain(reveals, reveal => reveal.Card == decoy);
        var discards = words.Groups["end"].Value.Contains("discards", StringComparison.Ordinal);
        Assert.Equal(discards ? ZoneType.Graveyard : ZoneType.Exile, pick.Zone);
        Assert.All(new[] { keep, bad, decoy }, card => Assert.Equal(ZoneType.Hand, card.Zone));
    }

    [Theory]
    [ThreeSeatPrintedLines(nameof(Drains))]
    public async Task ADrainReachesTheOpponentsThatItsWordsName(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = DrainsLife().Match(PrintedLines.Of(card).Single(line => line.Number == number).Text);
        var loss = int.Parse(words.Groups["loss"].Value, CultureInfo.InvariantCulture);
        var gain = int.Parse(words.Groups["gain"].Value, CultureInfo.InvariantCulture);
        var targeted = words.Groups["who"].Value == "target opponent";
        var condition = words.Groups["condition"].Success;
        await Play(condition);
        if (condition) await Play(false);

        async Task Play(bool lostLife)
        {
            var seat = new TestSeat(Deck: ["Island"]);
            using var game = new TestGame(seat, seat, seat);
            var (caster, other, third) = (game.Alice, game.Bob, game.Carol);
            if (lostLife) third.LoseLife(1);
            if (targeted) game.Script(caster).QueueTargets([third]);
            var fires = !condition || lostLife;

            switch (words.Groups["event"].Value)
            {
                case "When this creature dies":
                    game.Leave(game.Place(caster, name), ZoneType.Graveyard);
                    break;
                case "Whenever this creature attacks":
                    var attacker = (Permanent)game.Place(caster, name);
                    var blocker = (Permanent)game.Place(third, "Ornithopter");
                    game.Script(caster).QueueAttackers(new CombatPlan([new(attacker, third)]));
                    game.Script(third).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
                    await game.RunTurnAsync(caster);
                    break;
                default:
                    await game.EnterAsync(caster, name);
                    break;
            }

            await game.ResolveAsync();
            if (targeted) Assert.Equal(new object[] { other, third }, Assert.Single(game.Script(caster).TargetRequestsSeen).LegalCandidates);
            Assert.Equal(20 + (fires ? gain : 0), caster.LifeTotal);
            Assert.Equal(20 - (fires && !targeted ? loss : 0), other.LifeTotal);
            Assert.Equal(20 - (lostLife ? 1 : 0) - (fires ? loss : 0), third.LifeTotal);
        }
    }

    [Theory]
    [ThreeSeatPrintedLines(nameof(EndStepCounters))]
    public async Task OnlyTheThirdSeatLosesLifeAndTheEndStepStillTriggers(string name, int number)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = CountersAfterLoss().Match(PrintedLines.Of(row).Single(line => line.Number == number).Text);
        var targeted = words.Groups["who"].Value.StartsWith("target ", StringComparison.Ordinal);
        foreach (var lostLife in new[] { false, true })
        {
            using var game = new TestGame(new(Deck: ["Island"]), carol: new());
            var caster = game.Alice;
            var source = (Permanent)game.Place(caster, name);
            var chosen = targeted ? (Permanent)game.Place(caster, "Universal Automaton") : source;
            var decoy = (Permanent)game.Place(game.Carol, "Universal Automaton");
            if (targeted) game.Script(caster).QueueTargets([chosen]);
            if (lostLife) game.Carol.LoseLife(1);
            await game.BeginStepAsync(StepStateType.End);

            Assert.Equal(lostLife ? 1 : 0, chosen.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, decoy.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(lostLife && words.Groups["draw"].Success ? 1 : 0, caster.Zones.Hand.Count);
            Assert.Equal(20, game.Bob.LifeTotal);
        }
    }

    [Theory]
    [ThreeSeatPrintedLines(nameof(OtherGroups))]
    public async Task AnOpponentGroupIncludesBothOpponents(string name, int number)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = OpponentGroups().Match(PrintedLines.Of(row).Single(line => line.Number == number).Text);
        using var game = new TestGame(carol: new());
        var caster = game.Alice;
        var opponents = new[] { game.Bob, game.Carol };

        if (words.Groups["tap"].Success)
        {
            var team = game.Players.Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToArray();
            game.AddMana(caster, row.ManaCost!);
            Assert.True(await game.CastAsync(caster, game.Place(caster, name, ZoneType.Hand)));
            await game.ResolveAsync();
            Assert.Equal(new[] { false, true, true }, team.Select(card => card.IsTapped));
            Assert.Equal(new[] { true, false, false }, team.Select(card => card.HasEffectiveKeyword("Lifelink")));
            return;
        }

        var zone = words.Groups["graveyards"].Success ? ZoneType.Graveyard : ZoneType.Hand;
        var untouched = game.Place(caster, "Forest", zone);
        var stock = opponents.Select(p => game.Place(p, "Forest", zone)).ToArray();
        if (words.Groups["damage"].Success)
        {
            // CR 603.2c: one discard instruction on the third seat puts one trigger above the next priority round.
            game.Place(caster, name);
            game.Place(game.Carol, "Island", ZoneType.Hand);
            game.AddMana(caster, "2B");
            Assert.True(await game.CastAsync(caster, game.Place(caster, "Mind Rot", ZoneType.Hand), game.Carol));
            await game.ResolveAsync();
            Assert.Equal(19, game.Bob.LifeTotal);
            Assert.Equal(19, game.Carol.LifeTotal);
            Assert.Equal(20, caster.LifeTotal);
            Assert.Equal(ZoneType.Hand, stock[0].Zone);
            Assert.Equal(ZoneType.Graveyard, stock[1].Zone);
            return;
        }

        if (words.Groups["if"].Success) game.Carol.LoseLife(1);
        await game.EnterAsync(caster, name);
        await game.ResolveAsync();
        Assert.Equal(zone, untouched.Zone);
        Assert.All(stock, card => Assert.Equal(zone == ZoneType.Graveyard ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
        if (zone == ZoneType.Graveyard)
            Assert.Single(caster.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true, Name: "Lander Token" });
    }
}
