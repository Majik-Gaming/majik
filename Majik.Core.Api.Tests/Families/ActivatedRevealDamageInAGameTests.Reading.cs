using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedRevealDamageInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayCard);

    private static async Task PlayCard(string name)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]), new(Deck: ["Air Elemental", "Island"]));
        foreach (var seat in game.Players.Skip(2))
            game.Place(seat, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, "3RW");
        await game.ResolveAsync();
        var hits = game.Record<DamageDealtEvent>();
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));

        // The creature entered this turn. Haste lets it pay the tap immediately (CR 302.6, 702.10).
        Assert.True(await Activate(game, game.Alice, source));
        await game.ResolveAsync();

        Assert.Equal(4, Assert.Single(hits).Amount);
        Assert.All(game.Players, seat => Assert.Single(seat.Zones.Hand.CardsView));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task ThePrintedFrameRoundTripsAndPlaysItsReading()
    {
        var family = new ActivatedRevealDamageFamily();
        var card = EmbeddedCardRepository.Shared.GetByName(Alexander)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 2);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal(line.Text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var frame = Assert.IsType<ActivatedAbilityDef>(family.Define(reading)!.Value.Single());
        Assert.Empty(frame.Targets);
        Assert.IsType<EffectDef.RevealTopBatch>(frame.Effect);
        Assert.Null(family.Read(card, line.Text.Replace("a random opponent", "target opponent", StringComparison.Ordinal)));
        Assert.Null(family.Read(card, line.Text.Replace("Alexander deals", "Another creature deals", StringComparison.Ordinal)));
        await ProofRunner.For(new ActivatedRevealDamageProof()).Baseline(reading);
    }
}
