using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedDepartureEventGame : TriggerEventGame
{
    private const string AnotherNontokenCreatureDies = "Whenever another nontoken creature you control dies";
    private const string ReturnHead = "Whenever one or more noncreature permanents are returned to hand";
    private const string OpponentDeath = "Whenever a creature an opponent controls dies";
    internal const string EquippedDeath = "Whenever equipped creature dies";
    private sealed record SubjectsOfDeparture(List<Permanent> Cards, bool AddNoncopiableCounter);
    private readonly PerGame<SubjectsOfDeparture> _subjects = new();
    internal override string Id => "departure";

    internal override IReadOnlyList<string> Heads => [
        "Whenever another creature you control dies", "Whenever another creature you control leaves the battlefield",
        OpponentDeath,
        ReturnHead,
    ];

    internal override bool PlaysPrintedHead(string head) =>
        head is AnotherNontokenCreatureDies or EquippedDeath || base.PlaysPrintedHead(head);

    internal static bool WatchesReturnsToHand(string head) => head == ReturnHead;

    internal IReadOnlyList<Permanent> ObserveSubjects(TestGame game, bool testCopy = false)
    {
        var subjects = new SubjectsOfDeparture([], testCopy);
        _subjects[game] = subjects;
        return subjects.Cards;
    }

    internal override bool NamesPlayer(string head) => head == OpponentDeath;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        WatchesReturnsToHand(head) && (then is ReturnSpellInstructionGame or ReturnGroupInstructionGame
            || then is ReturnChosenInstructionGame && !words.Contains("creature", StringComparison.Ordinal)
            || then is ReturnTargetInstructionGame && (words.Contains("artifact", StringComparison.Ordinal)
                || words.Contains(" lands ", StringComparison.Ordinal)))
            ? "CR 603.2c, 603.10a: returning a noncreature can fire the ability again; this game plays independent firings."
            : null;

    // Two die, one is exiled, and a creature of the other side dies: "dies" counts two, "leaves the battlefield" three
    // of the two it is shown here (CR 700.4, 603.6c).
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        Cause(game, you, source, head, watch, beforeResolution: null, checkOwnDeath: false);

    internal async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch,
        Action? beforeResolution, bool checkOwnDeath)
    {
        if (head == EquippedDeath)
        {
            var equipped = Creature(game, you);
            source.AttachTo(equipped);
            DiesDrawProof.Kill(game, Creature(game, you));
            await game.ResolveAsync();
            var afterDeath = watch();
            DiesDrawProof.Kill(game, equipped);
            beforeResolution?.Invoke();
            await game.ResolveAsync();
            afterDeath(1);
            return;
        }
        if (WatchesReturnsToHand(head))
        {
            var otherSeat = game.Players.First(seat => seat != you);
            var first = game.Place(you, "Plains");
            var second = game.Place(you, "Island");
            var third = game.Place(you, "Forest");
            var wrongType = Creature(game, otherSeat);
            var wrongZone = (Permanent)game.Place(otherSeat, "Mountain");
            var pending = game.Services.Triggers.PendingCount;
            game.Leave(wrongType, ZoneType.Hand);
            game.Leave(wrongZone, ZoneType.Exile);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
            using (game.Game.EnterScope())
            {
                var resolution = ResolutionContext.For(you, null, null, chosenTargets: null);
                await game.Services.Zones.MoveCardsToAsync([new ZoneMove(first, ZoneType.Hand), new ZoneMove(second, ZoneType.Hand)], resolution);
                await game.Services.Zones.MoveCardsToAsync([new ZoneMove(third, ZoneType.Hand)], resolution);
            }
            Assert.Equal(2, game.Services.Triggers.QueuedSince(pending).Count(firing => firing.Source == source));
            var returned = watch();
            await game.ResolveAsync();
            returned(2);
            return;
        }
        var happened = watch();
        var subjects = _subjects.GetValueOrDefault(game);
        var actor = Actor(game, you, head);
        var other = actor == you ? game.Players.First(seat => seat != you) : you;
        if (head == AnotherNontokenCreatureDies)
        {
            using var scope = game.Game.EnterScope();
            await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 4, [CardSubtype.Soldier]),
                actor, ResolutionContext.For(actor, null, game.Context(actor), chosenTargets: null));
            var tokens = actor.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(creature => creature.IsToken && creature.HasSubtype(CardSubtype.Soldier)).ToArray();
            Assert.NotEmpty(tokens);
            foreach (var token in tokens) DiesDrawProof.Kill(game, token);
        }
        for (var death = 0; death < 2; death++)
        {
            var stolen = death == 0 && subjects is not null;
            var dying = Creature(game, stolen ? other : actor);
            if (stolen)
            {
                using var scope = game.Game.EnterScope();
                game.Services.Effects.Register(ControlEffects.Gain(dying, actor));
                // Copies retain the printed size, without the counter the creature had when it left (CR 707.2).
                if (subjects!.AddNoncopiableCounter) dying.Counters.Add(CounterType.PlusOnePlusOne, 1);
            }
            subjects?.Cards.Add(dying);
            DiesDrawProof.Kill(game, dying);
            if (beforeResolution is null) await game.ResolveAsync();
        }

        var exiled = Creature(game, actor);
        if (!head.EndsWith("dies", StringComparison.Ordinal)) subjects?.Cards.Add(exiled);
        game.Leave(exiled, ZoneType.Exile);
        if (beforeResolution is null) await game.ResolveAsync();
        DiesDrawProof.Kill(game, Creature(game, other));
        beforeResolution?.Invoke();
        await game.ResolveAsync();
        happened(head.EndsWith("dies", StringComparison.Ordinal) ? 2 : 3);

        // CR 603.10a: the source was present before its own death, but "another" excludes it.
        if (checkOwnDeath && head.StartsWith("Whenever another ", StringComparison.Ordinal) && source.IsPresentOnBattlefield)
        {
            var pending = game.Services.Triggers.PendingCount;
            DiesDrawProof.Kill(game, source);
            Assert.DoesNotContain(game.Services.Triggers.QueuedSince(pending), firing => firing.Source == source);
        }
    }
}
