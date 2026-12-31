using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observe the library-to-exile event and the permission independently of the definition reader.</summary>
internal sealed partial class TimedTopPlayObserver(TestGame game, Player you, string words, int announcedX = 0)
{
    [GeneratedRegex(@"^(?:you may )?exile the top (?:(?<count>[A-Za-z]+) cards|card) of your library(?:\.|, then choose one of them\.) (?:Choose one of them\. )?(?:(?:Until [^,]+, you)|You) may play (?:that card|it|those cards|them|cards exiled this way)(?: [^.]+)?\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

    internal static bool Reads(string words) => Printed().IsMatch(words);

    private bool ChoosesOne => words.Contains("choose one of them", StringComparison.OrdinalIgnoreCase);

    private int Count => Printed().Match(words).Groups["count"].Value switch
    {
        "" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6,
        "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "X" => announcedX, _ => 0,
    };

    private ExilePlayExpiry Deadline =>
        words.Contains("the end of your next turn", StringComparison.OrdinalIgnoreCase) ? ExilePlayExpiry.EndOfYourNextTurn
        : words.Contains("your next end step", StringComparison.OrdinalIgnoreCase) ? ExilePlayExpiry.UntilYourNextEndStep
        : ExilePlayExpiry.EndOfTurn;

    internal void Queue()
    {
        if (!ChoosesOne) return;
        for (var i = 0; i < 6; i++)
            game.Script(you).QueueFromRevealed((_, choices) => choices.LastOrDefault());
    }

    // CR 611.2a, 514.2. Each firing starts at the new top. Cleanup ends a this-turn
    // permission even when the permanent that granted it left before resolution.
    internal async Task ResolveFirings(int times)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Memnite"]);
        var library = you.Zones.Library.CardsView.Cast<Card>().ToArray();
        var top = library.Take(times * Count).ToArray();
        Queue();
        var check = Watch();
        await game.ResolveAsync();
        check(times);
        Assert.Equal(library.Skip(top.Length), you.Zones.Library.CardsView);
        Assert.All(top, card => Assert.Equal(ZoneType.Exile, card.Zone));
        if (Deadline != ExilePlayExpiry.EndOfTurn) return;
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.All(top, card =>
        {
            Assert.Equal(ZoneType.Exile, card.Zone);
            Assert.Null(card.RuntimeExileCastAllowedCaster);
            Assert.Null(card.RuntimeExileLandPlayAllowedPlayer);
        });
    }

    internal Action<int> Watch()
    {
        var before = you.Zones.Library.CardsView.Count;
        var moved = game.Record<CardMovedEvent>();
        return times =>
        {
            var exiled = moved.Where(e => e.FromZone == ZoneType.Library && e.ToZone == ZoneType.Exile)
                .Select(e => Assert.IsAssignableFrom<Card>(e.ArrivedCard)).ToArray();
            Assert.Equal(Math.Min(before, times * Count), exiled.Length);
            for (var i = 0; i < exiled.Length; i++)
            {
                var card = exiled[i];
                Assert.Same(you, card.Owner);
                Assert.Equal(ZoneType.Exile, card.Zone);
                Assert.False(card.IsExiledFaceDown);
                var granted = !ChoosesOne || (i + 1) % Count == 0 || i == exiled.Length - 1;
                Assert.Same(granted ? you : null, card.RuntimeExileCastAllowedCaster);
                Assert.Equal(granted ? Deadline : null, card.RuntimeExilePlayWindow?.Expiry);
            }
        };
    }
}
