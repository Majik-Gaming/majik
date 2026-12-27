using System.Text.RegularExpressions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class AttackLookCastEffectGame : TriggeredEffectGame
{
    internal const string Witness = "Dark Ritual";

    [GeneratedRegex(@"^look at the top (?:two|three|four|five|six|seven|eight|nine|ten) cards of your library\. "
        + @"You may cast an instant or sorcery spell with mana value less than or equal to (?:~|this creature)'s power "
        + @"from among them without paying its mana cost\. Put the rest on the bottom of your library in a random order$",
        RegexOptions.CultureInvariant)]
    private static partial Regex PrintedLook();

    internal override string Id => "attack-look-cast";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks",
        AttackLookCastInstructionGame.Example.Replace("this creature", "~", StringComparison.Ordinal));

    internal override TriggeredWords? Read(string trigger, string effect) => PrintedLook().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Majik.Core.Cards.Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, [Witness]);
        game.Script(you).QueueLibraryPick(eligible => eligible.First());
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Majik.Core.Cards.Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
            Assert.Equal(was[seat].Library - (seat == mine ? firings : 0), now[seat].Library);
    }
}
