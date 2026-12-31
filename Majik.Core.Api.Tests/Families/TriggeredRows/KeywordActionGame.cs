using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Xunit;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KeywordActionGame : TriggerInstructionGame
{
    private readonly PerGame<Permanent[]> _chosen = new();
    private readonly GoadGroupInstructionWitness _groupGoad = new();

    internal override string Id => "keyword-action";
    internal override IReadOnlyList<string> Words { get; } = [.. FixedKeywordGame.All.SelectMany(game => game.TriggerWords)];

    internal override bool IsControllerOnlyInstruction(string words) =>
        words is "proliferate" or "proliferate twice" or "proliferate, then proliferate again"
            or "venture into the dungeon" or "you take the initiative" or "the Ring tempts you"
        || FixedKeywordWords.Read(words)?.Game is BolsterKeywordGame or BlightKeywordGame;

    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame ? at.Excludes(this, head, words) : base.ExcludedByEvent(at, head, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (FixedKeywordWords.Read(words)?.Game is EndureKeywordGame)
        {
            if (at is SelfCyclesEventGame)
                return "CR 701.63a, 702.29a: the cycled card was never a permanent of this event.";
            if (at is SelfMeetsCreatureInCombatEventGame or WatchedEntryEventGame or AttachedAttackEventGame or ObjectAttackEventGame
                || at is BlockChangeEventGame || NamesActingCreature(at, head) || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head))
                return null;
            if (!at.ItNamesSourceFor(head)) return "CR 201.5: this event names no permanent as 'it'.";
        }
        if (!IsControllerOnlyInstruction(words) && (at.Id is ("first-main-phase"
                or "watched-enters-or-attacks" or "self-attack-with-another-bearer")
            || head == EachStepEventGame.Combat))
            return "CR 603.2: this event has a narrower instruction proof.";
        return FixedKeywordWords.Read(words)!.Game.Excludes(at, head, words);
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (Designation(words))
        {
            if (GoadGroupInstructionWitness.Reads(words))
            {
                _groupGoad.Arrange(game, you, words);
                return;
            }
            var foe = Opponents(game, you)[^1];
            var who = words.EndsWith("you control", StringComparison.Ordinal) ? you : foe;
            if (words.Contains("target creature", StringComparison.Ordinal))
            {
                var cap = words.StartsWith("up to three ", StringComparison.Ordinal) ? 3 : 1;
                var targets = Enumerable.Range(0, cap + 1).Select(_ => TriggerEventGame.Creature(game, who)).ToArray();
                var otherDefender = words.EndsWith("defending player controls", StringComparison.Ordinal)
                    ? TriggerEventGame.Creature(game, Opponents(game, you).FirstOrDefault(player => player != foe) ?? you) : null;
                _chosen[game] = targets;
                game.Script(you).OtherTargets = request =>
                {
                    Assert.Equal(cap, request.MaxTargets);
                    Assert.Equal(words.Contains("up to ", StringComparison.Ordinal) ? 0 : 1, request.MinTargets);
                    Assert.All(targets, target => Assert.Contains(target, request.LegalCandidates));
                    if (otherDefender is not null) Assert.DoesNotContain(otherDefender, request.LegalCandidates);
                    if (words.Contains("other target", StringComparison.Ordinal)) Assert.DoesNotContain(source, request.LegalCandidates);
                    return targets.Take(cap).Cast<object>().ToArray();
                };
            }
            else if (words == "all suspected creatures are no longer suspected")
            {
                _chosen[game] = [TriggerEventGame.Creature(game, you), TriggerEventGame.Creature(game, foe)];
                foreach (var creature in _chosen[game]) SuspectAction.Apply(creature, creature.Ref);
            }
            return;
        }
        var action = FixedKeywordWords.Read(words)!;
        action.Arrange(game, you);
        if (action.Target is not null)
        {
            var target = action.Target == "land you control" ? game.Place(you, "Forest") : TriggerEventGame.Creature(game, you);
            game.Script(you).OtherTargets = _ => [target];
        }
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (Designation(words))
        {
            if (GoadGroupInstructionWitness.Reads(words)) return _groupGoad.Watch(game, you, source, words);
            if (words == "all suspected creatures are no longer suspected")
                return times => Assert.All(_chosen[game], target =>
                {
                    Assert.Equal(times == 0, target.IsSuspected);
                    Assert.Equal(times == 0, CombatAbilities.HasMenace(target));
                    Assert.Equal(times == 0, CombatAbilities.HasCantBlock(target));
                });

            if (words.EndsWith("can't block this turn. Goad it", StringComparison.Ordinal))
            {
                var target = _chosen[game][0];
                return times =>
                {
                    Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target));
                    Assert.Equal(times > 0, game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
                    Assert.False(game.Game.IsGoadedBy(you, _chosen[game][1]));
                };
            }
            var chosen = words.Contains("target creature", StringComparison.Ordinal) ? _chosen[game][0]
                : words.EndsWith("enchanted creature", StringComparison.Ordinal) ? source.AttachedTo : source;
            return FixedKeywordWords.Read(words)!.Watch(game, you, source, chosen);
        }
        if (FixedKeywordWords.Read(words) is not { Game: EndureKeywordGame } action)
            return base.WatchFor(at, game, you, source, head, words);
        var subject = at switch
        {
            SelfMeetsCreatureInCombatEventGame => SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source),
            ActionCompletedEventGame completed when NamesActingCreature(at, head) => completed.Subject(game),
            AttachedAttackEventGame => AttachedAttackEventGame.NamedCreature(source),
            ObjectAttackEventGame => ObjectAttackEventGame.MatchingAttacker(game, you, head),
            WatchedDamageEventGame when WatchedDamageEventGame.NamesCreature(head) => WatchedDamageEventGame.NamedCreature(game, source),
            WatchedEntryEventGame => null,
            BlockChangeEventGame => Xunit.Assert.Single(BlockChangeEventGame.PronounSubjects(game, source, head, words)),
            _ => source,
        };
        var controller = at is WatchedEntryEventGame ? TriggerEventGame.Actor(game, you, head)
            : subject == source ? you : subject!.Controller!;
        var counters = at is WatchedEntryEventGame
            || source.Owner == you && subject is { IsPresentOnBattlefield: true };
        EndureKeywordGame.Answer(game, controller, counters);
        return EndureKeywordGame.WatchChoice(game, controller, action.Count, subject, counters);
    }

    internal static bool Designation(string words) => FixedKeywordWords.Read(words)?.Game is SuspectKeywordGame or GoadKeywordGame
        || GoadGroupInstructionWitness.Reads(words)
        || words is "all suspected creatures are no longer suspected"
        || words.EndsWith("can't block this turn. Goad it", StringComparison.Ordinal);

    // "Whenever a creature you control explores, it endures 2": "it" is the creature that explored.
    private static bool NamesActingCreature(TriggerEventGame at, string head) =>
        at is ActionCompletedEventGame && ActionCompletedEventGame.NamesCreature(head);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        FixedKeywordWords.Read(words)!.Watch(game, you, source, null);
}
