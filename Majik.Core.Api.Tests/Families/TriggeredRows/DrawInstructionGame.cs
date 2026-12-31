using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawInstructionGame : TriggerInstructionGame
{
    internal override string Id => "draw";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (!words.EndsWith("that many cards", StringComparison.Ordinal))
            return at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;

        if (at is YourCastEventGame && YourCastEventGame.CountsSpellTargets(head)) return null;
        return at.NoDamageAmount(head) is null
            ? null : "CR 115.9a, 120.4b: these words need the amount of a combat hit or the cast's announced target count.";
    }

    internal override IReadOnlyList<string> Words =>
        [
        "draw a card", "draw two cards", "you draw a card", "you may draw a card", "draw that many cards",
        "you may draw that many cards",
    ];

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words)
    {
        if (at is DamageReceivedSelfEventGame && source.GetEffectiveToughness() <= 0)
            game.Place(you, "Forest", Majik.Core.Zones.ZoneType.Hand);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Watch(game, you, source, words, checkDamageQuestion: at.NoDamageAmount(head) is null);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, source, words, checkDamageQuestion: false);

    private static Action<int> Watch(TestGame game, Player you, Permanent source, string words, bool checkDamageQuestion)
    {
        var before = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var eventAmount = words.EndsWith("that many cards", StringComparison.Ordinal);
        var amount = eventAmount ? game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Concat(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>())
            .Where(firing => firing.Source == source)
            .Sum(firing => firing.TriggeringAmount ?? throw new InvalidOperationException("The event must supply an amount.")) : Number(words);
        if (eventAmount) Assert.True(amount > 0);
        var optional = checkDamageQuestion && eventAmount && words.StartsWith("you may ", StringComparison.Ordinal);
        var asked = game.Script(you).YesNoAsked.Count;
        var questions = optional ? game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Concat(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>())
            .Where(firing => firing.Source == source)
            .Select(firing => firing.TriggeringAmount!.Value).Order().ToArray() : [];
        return times =>
        {
            if (optional)
                Assert.Equal(questions.Select(n => $"{source.Name}: draw {n} {(n == 1 ? "card" : "cards")}?").Order(),
                    game.Script(you).YesNoAsked.Skip(asked).Order());
            // The actor of an entry keeps no card in hand: what entered left it.
            var count = eventAmount && times > 0 ? amount : times * amount;
            foreach (var (seat, hand) in before) Assert.Equal(hand + (seat == you ? count : 0), seat.Zones.Hand.GetCards().Count());
        };
    }
}
