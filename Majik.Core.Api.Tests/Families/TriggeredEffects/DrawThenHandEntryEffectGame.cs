using System.Runtime.CompilerServices;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawThenHandEntryEffectGame : TriggeredEffectGame
{
    internal const string Words = "draw three cards. You may put up to three land cards from your hand onto the battlefield tapped";

    private static readonly ConditionalWeakTable<TestGame, List<Permanent>> Held = [];

    internal override string Id => "draw-then-hand-entry";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Words ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Draws = 3 } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        Held.GetOrCreateValue(game).AddRange(ArrangeLands(game, you));

    internal static IReadOnlyList<Permanent> ArrangeLands(TestGame game, Player you)
    {
        var held = new List<Permanent>();
        for (var i = 0; i < 12; i++) held.Add((Permanent)game.Place(you, "Forest", ZoneType.Hand));
        game.Script(you).OtherDeclarativeChoice = request =>
            request is { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay, Optional: true }
                && request.Description.StartsWith("You may put up to ", StringComparison.Ordinal)
                && request.Description.EndsWith(" from your hand onto the battlefield tapped, or choose none", StringComparison.Ordinal)
                && (request.Description.Contains(" land cards from your hand", StringComparison.Ordinal)
                    || request.Description.Contains(" land card from your hand", StringComparison.Ordinal))
                ? request.Candidates.OfType<Permanent>().Where(held.Contains).Take(request.Max).ToArray()
                : null;
        return held;
    }

    internal override bool ChangesUnnamed(Permanent permanent)
    {
        if (permanent is not Creature
            || EmbeddedCardRepository.Shared.GetByName(permanent.Name)?.OracleText is not { } text
            || !text.Contains("power and toughness are each equal to the number of differently named lands you control", StringComparison.Ordinal))
            return false;
        var size = permanent.Controller!.Zones.Battlefield.CardsView.Where(card => card.HasType(CardType.Land))
            .Select(card => card.Name).Distinct(StringComparer.Ordinal).Count();
        Assert.Equal((size, size), (permanent.GetEffectivePower(), permanent.GetEffectiveToughness()));
        return true;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var moved = 3 * firings;
        var entered = Held.GetOrCreateValue(game).Where(card => card.Zone == ZoneType.Battlefield).ToArray();
        Assert.Equal(moved, entered.Length);
        Assert.All(entered, card => Assert.Equal((you, true), (card.Controller, card.IsTapped)));

        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var moves = seat == mine ? moved : 0;
            Assert.Equal(was[seat].Battlefield.Concat(Enumerable.Repeat("Forest", moves)).Order(), now[seat].Battlefield.Order());
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - moves, now[seat].Library);
            Assert.Equal((was[seat].Life, was[seat].Exile), (now[seat].Life, now[seat].Exile));
        }
    }
}
