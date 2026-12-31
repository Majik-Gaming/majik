using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KeywordActionGame : TriggerInstructionGame
{
    internal override string Id => "keyword-action";
    internal override IReadOnlyList<string> Words { get; } = [.. FixedKeywordGame.All.SelectMany(game => game.TriggerWords)];

    internal override bool IsControllerOnlyInstruction(string words) =>
        words is "proliferate" or "venture into the dungeon" or "you take the initiative"
        || FixedKeywordWords.Read(words)?.Game is BolsterKeywordGame or BlightKeywordGame;

    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame ? at.Excludes(this, head, words) : base.ExcludedByEvent(at, head, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (FixedKeywordWords.Read(words)?.Game is EndureKeywordGame)
        {
            if (at is SelfCyclesEventGame)
                return "CR 701.63a, 702.29a: the cycled card was never a permanent of this event.";
            if (at is SelfMeetsCreatureInCombatEventGame or WatchedEntryEventGame
                || head is EachStepEventGame.Upkeep or EachStepEventGame.EachPlayersUpkeep
                    or "At the beginning of your upkeep") return null;
            if (!at.ItNamesSourceFor(head))
                return "CR 701.63a: 'it' needs one named permanent or the source of an upkeep ability.";
        }
        if (!IsControllerOnlyInstruction(words) && (at.Id is ("first-main-phase"
                or "watched-enters-or-attacks" or "self-attack-with-another-bearer")
            || head == EachStepEventGame.Combat))
            return "CR 603.2: this event has a narrower instruction proof.";
        return FixedKeywordWords.Read(words)!.Game.Excludes(at, head, words);
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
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
        if (FixedKeywordWords.Read(words) is not { Game: EndureKeywordGame } action)
            return base.WatchFor(at, game, you, source, head, words);
        var subject = at is SelfMeetsCreatureInCombatEventGame ? SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source)
            : at is WatchedEntryEventGame ? null : source;
        var controller = subject?.Controller ?? (at is WatchedEntryEventGame && head.Contains("an opponent controls", StringComparison.Ordinal)
            ? game.Players.Last(seat => seat != you) : you);
        var counters = at is WatchedEntryEventGame
            || source.Owner == you && subject is { IsPresentOnBattlefield: true };
        EndureKeywordGame.Answer(game, controller, counters);
        return EndureKeywordGame.WatchChoice(game, controller, action.Count, subject, counters);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        FixedKeywordWords.Read(words)!.Watch(game, you, source, null);
}
