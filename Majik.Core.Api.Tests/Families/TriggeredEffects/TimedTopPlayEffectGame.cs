using System.Runtime.CompilerServices;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TimedTopPlayEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Action<int>> _before = new();

    internal override string Id => "exile-top-choose-play";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", TimedTopPlayInstructionGame.Example);

    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !FamilyCards.HandWritten(card.Name)
        || !line.RecordText.Contains("exile the top ", StringComparison.Ordinal)
        || !line.RecordText.Contains(" may play ", StringComparison.Ordinal);

    internal override TriggeredWords? Read(string trigger, string effect) => TimedTopPlayObserver.Reads(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
        } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);
        var observer = new TimedTopPlayObserver(game, you, words.OwnWords!);
        observer.Queue();
        _before.AddOrUpdate(game, observer.Watch());
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        _before.GetValue(game, _ => throw new InvalidOperationException("Timed exile was not arranged."))(firings);
        SameSeats(was, now);
    }
}
