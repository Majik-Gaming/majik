using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopBatchInAGameTests
{
    private const string SpellName = "Reveal Batch Fixture";

    [Fact]
    public async Task FourTopsArePublicTogetherAndTheResultSurvivesOrderedDrawsAndDredge()
    {
        using var game = new TestGame(
            new(Deck: ["Forest", "Forest"]),
            new(Deck: ["Grizzly Bears", "Forest"]),
            new(Deck: ["Island", "Forest"]),
            dave: new(Deck: ["Air Elemental", .. Enumerable.Repeat("Forest", 5)]));
        var dave = game.Players[3];
        var tops = game.Players.Select(player => player.Zones.Library.CardsView[0]).ToArray();
        Assert.Equal(new[] { "Forest", "Grizzly Bears", "Island", "Air Elemental" }, tops.Select(card => card.Name));
        var imp = game.Place(dave, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(dave).QueueYesNo(true);
        game.SetTurn(game.Carol);
        var spell = game.Place(game.Alice, DefinitionBuild.Build(Definition(), game.Alice), ZoneType.Hand);
        var order = new List<ICard>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            Assert.Equal(ZoneType.Library, e.From);
            Assert.Equal(ZoneType.Library, e.Card.Zone);
            foreach (var viewer in game.Players)
            {
                Assert.All(tops, card => Assert.True(SeatCardView.Of(viewer, card).MayKnowFace));
                Assert.All(game.Players.SelectMany(player => player.Zones.Library.CardsView.Skip(1)),
                    card => Assert.False(SeatCardView.Of(viewer, card).MayKnowFace));
                var payload = EventPayloadBuilder.Build(e, viewer);
                Assert.Equal(e.Card.InstanceId, payload.GetProperty("cardId").GetGuid());
                Assert.Equal(e.Card.Name, payload.GetProperty("cardName").GetString());
            }

            order.Add(e.Card);
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => order.Add(e.Card));
        var life = game.Record<LifeChangedEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(new[] { tops[2], tops[3], tops[0], tops[1], tops[2], tops[0], tops[1] }, order);
        Assert.Equal(ZoneType.Hand, imp.Zone);
        Assert.Equal(ZoneType.Graveyard, tops[3].Zone);
        Assert.Equal(new[] { 2, 5 }, life.Select(e => e.NewLife - e.PreviousLife));
    }

    private static EffectDef DrawEach() => new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(1));

    private static CardDefinition Definition(EffectDef? effect = null) =>
        CardDefinition.Instant(SpellName, "{0}").WithSpell(new SpellDef(default,
            effect ?? Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainCount(), GainMaximum()))))).Build();
}
