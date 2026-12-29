using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PopulateKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^populate$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "populate";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["populate"];

    internal override void Arrange(TestGame game, Player you, int count) =>
        TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(Power: 2, Toughness: 2, Subtypes: [CardSubtype.Bear]),
            you, game.Services.Zones);

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CopyEntersAgain(head);

    internal override void CheckObjects(KeywordActionEvent action) =>
        Assert.All(action.Objects, token => Assert.True(Assert.IsAssignableFrom<Permanent>(token).IsToken));
}
