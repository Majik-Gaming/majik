using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"create a token that's a copy of ..." (CR 608.2h, 707.2): the source, the permanent that entered or a target.
/// Each named creator gets a token with the original's name, size and abilities.</summary>
internal sealed class TokenCopyInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;
    private const string ArtifactToken = "create a token that's a copy of target artifact token you control";
    private readonly PerGame<Permanent> _artifact = new();

    internal override string Id => "token-copy";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (at.CopyEntersAgain(head) is { } repeats) return repeats;
        if (at is ActionCompletedEventGame && ActionCompletedEventGame.NamesCreature(head)
            || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)) return null;
        if (at is BlockChangeEventGame && (words.EndsWith("of it", StringComparison.Ordinal)
            || words.EndsWith("of that creature", StringComparison.Ordinal) && BlockChangeEventGame.NamesOtherCreature(head))) return null;
        if (at is WatchedDepartureEventGame && !WatchedDepartureEventGame.WatchesReturnsToHand(head)) return null;
        if (words.EndsWith("of it", StringComparison.Ordinal) && at is not (WatchedEntryEventGame or SelfMeetsCreatureInCombatEventGame or ObjectAttackEventGame or AttachedAttackEventGame))
        {
            if (!at.ItNamesSource) return "CR 603.2, 707.2: the event does not name the object to copy as 'it'.";
        }
        return words.EndsWith("of that creature", StringComparison.Ordinal) && at is not (WatchedEntryEventGame or SelfMeetsCreatureInCombatEventGame or ObjectAttackEventGame or AttachedAttackEventGame)
            ? "CR 603.2, 707.2: the object to copy must be one creature the event names." : null;
    }

    internal override IReadOnlyList<string> Words =>
    [
        "create a token that's a copy of this creature", "you may create a token that's a copy of this creature",
        "create two tokens that are copies of it", "create a token that's a copy of that creature",
        "that creature's controller creates a token that's a copy of that creature",
        "each opponent creates a token that's a copy of this creature",
        "target opponent creates a token that's a copy of this creature",
        "create a token that's a copy of target creature you control",
        "create a token that's a copy of target creature you control, except it isn't legendary",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains("target ", StringComparison.Ordinal)) return;
        if (words == ArtifactToken)
        {
            using var scope = game.Game.EnterScope();
            var token = TokenFactory.CreateTreasure(you, game.Services.Zones, entersTapped: true);
            token.Counters.Add(CounterType.Stun);
            _artifact[game] = token;
            var nontoken = game.Place(you, "Mind Stone");
            var foreign = TokenFactory.CreateTreasure(Opponents(game, you)[0], game.Services.Zones);
            var script = game.Script(you);
            var other = script.OtherTargets;
            script.OtherTargets = request =>
            {
                if (request.Description != "target artifact token you control") return other?.Invoke(request) ?? [];
                Assert.Contains(token, request.LegalCandidates);
                Assert.DoesNotContain(nontoken, request.LegalCandidates);
                Assert.DoesNotContain(foreign, request.LegalCandidates);
                return [token];
            };
            return;
        }
        if (words.StartsWith("target opponent ", StringComparison.Ordinal))
        {
            // CR 707.2: copies can receive the same trigger later, controlled by a different seat.
            foreach (var player in game.Players)
            {
                var script = game.Script(player);
                var other = script.OtherTargets;
                script.OtherTargets = request => request.LegalCandidates.OfType<Player>().LastOrDefault() is { } opponent
                    ? [opponent] : other?.Invoke(request) ?? [];
            }
            return;
        }
        if (words.Contains("target creature token that entered", StringComparison.Ordinal))
        {
            var original = TriggerEventGame.Creature(game, you);
            var token = TokenFactory.CreateCopies(original, you, zones: game.Services.Zones).First();
            for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([token]);
        }
        else
            for (var i = 0; i < Spares; i++)
                game.Script(you).QueueTargets([TriggerEventGame.Creature(game, you)]);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (words == ArtifactToken) return WatchArtifact(game, you);
        if (words.EndsWith("of it", StringComparison.Ordinal) && at is SelfDeathEventGame or SelfLeavesEventGame)
            return Watch(game, you, source, words, you, exactCount: true, departed: [source]);
        if (words.EndsWith("of it", StringComparison.Ordinal) || words.EndsWith("of that creature", StringComparison.Ordinal))
        {
            var named = at switch
            {
                ActionCompletedEventGame completed when ActionCompletedEventGame.NamesCreature(head) => completed.Subject(game),
                WatchedDamageEventGame when WatchedDamageEventGame.NamesCreature(head) => WatchedDamageEventGame.NamedCreature(game, source),
                _ => null,
            };
            if (named is not null)
            {
                var expectedController = words.StartsWith("that creature's controller ", StringComparison.Ordinal)
                    ? named.Controller : you;
                return Watch(game, you, source, words, expectedController, named);
            }
        }
        if (at is BlockChangeEventGame
            && (words.EndsWith("of it", StringComparison.Ordinal) || words.EndsWith("of that creature", StringComparison.Ordinal)))
        {
            var named = BlockChangeEventGame.PronounSubjects(game, source, head,
                words.EndsWith("of that creature", StringComparison.Ordinal) ? "that creature" : "it");
            var original = named[0];
            var controller = words.StartsWith("that creature's controller ", StringComparison.Ordinal) ? original.Controller : you;
            return Watch(game, you, source, words, controller, original, exactCount: true);
        }
        Player? namedController = words.StartsWith("that creature's controller ", StringComparison.Ordinal)
            ? at switch
            {
                AttachedAttackEventGame => AttachedAttackEventGame.NamedCreature(source).Controller,
                SelfMeetsCreatureInCombatEventGame => SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source).Controller,
                ObjectAttackEventGame when head != ObjectAttackEventGame.Yours => InstructionGame.Opponent(game, you),
                WatchedDepartureEventGame => TriggerEventGame.Actor(game, you, head),
                _ => null,
            } : null;
        return Watch(game, you, source, words, namedController, departed:
            at is WatchedDepartureEventGame departure && !WatchedDepartureEventGame.WatchesReturnsToHand(head)
                && (words.EndsWith("of it", StringComparison.Ordinal) || words.EndsWith("of that creature", StringComparison.Ordinal))
                ? departure.ObserveSubjects(game, testCopy: true) : null);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        words == ArtifactToken ? WatchArtifact(game, you) : Watch(game, you, source, words, null);

    private Action<int> WatchArtifact(TestGame game, Player you)
    {
        var original = _artifact[game];
        // The source itself can be a token in a copy scenario (CR 707.2).
        var before = you.Zones.Battlefield.CardsView.ToHashSet();
        return times =>
        {
            var copies = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(token => token.IsToken && !before.Contains(token)).ToArray();
            Assert.Equal(times * TokenAndCounterMultiplier(you), copies.Length);
            foreach (var copy in copies)
            {
                // CR 707.2: a copy gets the printed ability, without the tapped status or counters.
                Assert.Equal(original.Name, copy.Name);
                Assert.Same(you, copy.Owner);
                var mana = copy.Abilities.OfType<IManaAbility>().ToArray();
                Assert.Equal(original.Abilities.OfType<IManaAbility>().Select(ability => ability.ManaGenerated),
                    mana.Select(ability => ability.ManaGenerated));
                Assert.All(mana, ability => Assert.True(ability.TapsAsCost && ability.CostSacrificesOnlyItsSource));
                Assert.False(copy.IsTapped);
                Assert.Equal(0, copy.Counters.Count(CounterType.Stun));
            }
        };
    }

    private static Action<int> Watch(TestGame game, Player you, Permanent source, string words, Player? namedController,
        Permanent? named = null, bool exactCount = false, IReadOnlyList<Permanent>? departed = null)
    {
        var each = Number(words);
        var original = source.Name;
        var eachOpponent = words.StartsWith("each opponent ", StringComparison.Ordinal);
        var targetOpponent = words.StartsWith("target opponent ", StringComparison.Ordinal);
        var madeByOriginal = new List<Permanent>();
        if (eachOpponent || targetOpponent)
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token }
                    && game.Services.Stack.CurrentlyResolving is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, source))
                    madeByOriginal.Add(token);
            });
        Permanent[] Tokens(Player seat) => [.. seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken)];
        var before = game.Players.SelectMany(Tokens).ToHashSet();
        return times =>
        {
            IReadOnlyList<Permanent> made = eachOpponent || targetOpponent
                ? madeByOriginal : game.Players.SelectMany(Tokens).Where(token => !before.Contains(token)).ToArray();
            var creators = eachOpponent ? Opponents(game, you) : targetOpponent ? [Opponents(game, you)[^1]] : [namedController ?? you];
            Assert.All(made, token => Assert.Contains(token.Controller, creators));
            Assert.All(made, token => Assert.DoesNotContain(Majik.Core.Cards.Types.CardSupertype.Legendary, token.Supertypes));
            if ((named ?? departed?.FirstOrDefault()) is Creature subject)
                Assert.All(made, token =>
                {
                    var copy = Assert.IsAssignableFrom<Creature>(token);
                    Assert.Equal((subject.Name, subject.BasePower, subject.BaseToughness),
                        (copy.Name, copy.BasePower, copy.BaseToughness));
                    if (departed is not null)
                        Assert.Equal(0, copy.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
                });
            if (times == 0) Assert.Empty(made);
            else
            {
                Assert.NotEmpty(made);
                Assert.All(made, token => Assert.Contains(token.Name, new[] { original, "Fixture Grunt" }));
                // A copy of the source can trigger on later events (CR 707.2).
                foreach (var creator in creators)
                {
                    var expected = times * each * TokenAndCounterMultiplier(creator);
                    var count = made.Count(token => token.Controller == creator);
                    if (exactCount || eachOpponent || targetOpponent || made.All(token => token.Name == "Fixture Grunt"))
                        Assert.Equal(expected, count);
                    else
                        Assert.True(count >= expected, $"{count} tokens for {times} triggers");
                }
            }
        };
    }
}
