using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Xunit;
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

    internal override bool NamesSubject => true;

    internal override void Arrange(TestGame game, Player you, int count) => Answer(game, you, counters: true);

    internal static void Answer(TestGame game, Player player, bool counters)
    {
        var script = game.Script(player);
        script.OtherOptionalAnswer = () => counters;
        var other = script.OtherDeclarativeYesNoAnswer;
        script.OtherDeclarativeYesNoAnswer = question => question.Contains("white Spirit", StringComparison.Ordinal)
            ? counters : other?.Invoke(question);
    }

    internal static Action<int> WatchChoice(TestGame game, Player controller, int count, Permanent? subject, bool counters)
    {
        var actions = game.Record<KeywordActionEvent>();
        var placements = game.Record<CounterAddedEvent>();
        var before = Spirits(controller).ToHashSet();
        return times =>
        {
            var endured = actions.Where(action => action.Action == "endure").ToArray();
            Assert.Equal(times, endured.Length);
            foreach (var action in endured)
            {
                Assert.Equal(count, action.Amount);
                Assert.Same(controller, action.Player);
                if (counters)
                {
                    var recipient = Assert.IsType<Permanent>(Assert.Single(action.Objects), exactMatch: false);
                    if (subject is not null) Assert.Same(subject, recipient);
                    else Assert.Equal("Fixture Grunt", recipient.Name);
                }
                else Assert.Empty(action.Objects);
            }

            var growth = placements.Where(placement => placement.CounterType == CounterType.PlusOnePlusOne).ToArray();
            Assert.Equal(counters ? times : 0, growth.Length);
            Assert.All(growth, placement => Assert.Equal(count, placement.Amount));
            Spirit(count).Compare(controller, Spirits(controller).Where(token => !before.Contains(token)), counters ? 0 : times);
        };
    }

    internal static TriggeredCreatureToken Spirit(int count) => new(count, count, ManaColor.White, CardSubtype.Spirit, false);

    internal static IEnumerable<Permanent> Spirits(Player player) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card is { IsToken: true, Name: "Spirit Token" });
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
