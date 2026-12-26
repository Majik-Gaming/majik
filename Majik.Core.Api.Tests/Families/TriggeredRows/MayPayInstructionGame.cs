using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may pay {mana}. If you do, ..." (CR 118.12, 608.2c): the payment is made once for each time the ability
/// resolves, by "you", and the instruction of another row happens as that row's game says; declined, neither happens.</summary>
internal sealed class MayPayInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers, times the dearest cost.
    private const int Lands = 24;
    private const string IfYouDo = ". If you do, ";

    internal override string Id => "may-pay";

    internal override IReadOnlyList<string> Words =>
    [
        "you may pay {1}. If you do, draw a card",
        "you may pay {1}{G}. If you do, you gain 3 life",
        "you may pay {2}. If you do, destroy target artifact",
    ];

    private readonly Dictionary<TestGame, Permanent[]> _lands = [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        _lands[game] = [.. Enumerable.Range(0, Lands).Select(_ => (Permanent)game.Place(you, "Forest"))];
        Inner(words).Arrange(game, you, source, head, Paid(words));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var lands = _lands[game];
        var tapped = lands.Count(land => land.IsTapped);
        var price = ManaCost.Parse(words["you may pay ".Length..words.IndexOf(IfYouDo, StringComparison.Ordinal)]).TotalValue;
        var inner = Inner(words).Watch(game, you, source, Paid(words));
        return times =>
        {
            Assert.Equal(tapped + times * price, lands.Count(land => land.IsTapped));
            inner(times);
        };
    }

    internal override Task Finish(TestGame game, Player you) => Task.CompletedTask;

    private static string Paid(string words) => words[(words.IndexOf(IfYouDo, StringComparison.Ordinal) + IfYouDo.Length)..];

    private static TriggerInstructionGame Inner(string words) => All.Single(game => game.Id == (
        Paid(words).StartsWith("draw", StringComparison.Ordinal) ? "draw"
        : Paid(words).StartsWith("destroy", StringComparison.Ordinal) ? "destroy-target" : "gain-life"));
}
