using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A life-gain instruction that counts current land names as it resolves (CR 201.2a, 608.2h).</summary>
internal sealed class DistinctLandLifeGainEffectGame : TriggeredEffectGame
{
    private const string Instruction = "you gain life equal to the number of differently named lands you control";

    internal override string Id => "distinct-land-life-gain";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Instruction);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Instruction ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var island = (Permanent)game.Place(you, "Island");
        var copy = (Permanent)game.Place(you, "Mountain");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, island);
        game.Place(you, "Plains");
        game.Place(game.Players.First(seat => seat != you), "Swamp");
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var lands = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(card => card.Controller == you && CurrentCharacteristics.HasType(card, CardType.Land));
        var names = lands.SelectMany(CardNames.Of).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var mine = game.Players.ToList().IndexOf(you);

        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + (seat == mine ? names * firings : 0), now[seat].Life);
        }
    }
}
