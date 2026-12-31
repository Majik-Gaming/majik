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

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        FixedKeywordWords.Read(words)!.Watch(game, you, source, null);
}
