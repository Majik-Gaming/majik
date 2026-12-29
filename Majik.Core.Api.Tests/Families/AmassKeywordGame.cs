using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class AmassKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^amass [a-z]+s (?<count>[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "amass";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["amass Goblins 4"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame or WatchedEntersOrDiesEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;

    internal override void CheckObjects(KeywordActionEvent action) =>
        Assert.True(Assert.IsAssignableFrom<Permanent>(Assert.Single(action.Objects)).HasSubtype(CardSubtype.Army));
}
