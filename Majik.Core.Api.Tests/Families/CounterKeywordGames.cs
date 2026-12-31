using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class BolsterKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^bolster (?<count>[1-9][0-9]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "bolster";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["bolster 2"];

    internal override void Arrange(TestGame game, Player you, int count) => game.Place(you, "Ornithopter");
}

internal sealed partial class EndureKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^(?<subject>it|this creature|~|[A-Z][a-z]+) endures (?<count>[1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "endure";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["it endures 2"];
    internal override bool UsesSubjectsController => true;

    internal override void Arrange(TestGame game, Player you, int count) =>
        game.Script(you).OtherDeclarativeYesNoAnswer = question => question.Contains("white Spirit", StringComparison.Ordinal) ? true : null;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame or WatchedEntersOrDiesEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;
}

internal sealed partial class BlightKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^blight (?<count>[1-9][0-9]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "blight";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["blight 2"];

    internal override void Arrange(TestGame game, Player you, int count) => game.Place(you, "Hill Giant");
}
