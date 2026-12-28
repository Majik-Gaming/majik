using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedOpponentExileCastFamily.FamilyName)]
public sealed partial class OpponentExileCastInAGameTests
{
    private const string Uhura = "Lieutenant Nyota Uhura";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(_ => new OpponentExileCastInAGameTests()
        .TheActivatedAbilityCastsOneSpellAndBottomsTheRest(2));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheActivatedAbilityCastsOneSpellAndBottomsTheRest(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)await ScenarioKit.Cast(game, you, Uhura, "2U");
        await game.ResolveAsync();
        Assert.Equal(2, source.GetEffectivePower());
        Assert.Equal(3, source.GetEffectiveToughness());
        Assert.True(source.HasSummoningSickness);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.AddMana(you, "4");
        Assert.False(await game.ActivateAsync(you, ability, foe));
        source.ClearSummoningSickness();

        var deeper = foe.Zones.Library.CardsView[0];
        var bear = PutOnTop(game, foe, "Grizzly Bears");
        var secondSpell = PutOnTop(game, foe, "Divination");
        var draw = PutOnTop(game, foe, "Opt");
        game.Place(you, "Island");
        game.Place(you, "Island");
        game.Place(you, "Forest");
        var moves = game.Record<CardMovedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(you).QueueChoice(options =>
        {
            Assert.Same(draw, options[0]);
            Assert.Same(secondSpell, options[1]);
            Assert.Equal(2, options.Count);
            Assert.Equal(ZoneType.Exile, bear.Zone);
            return [draw];
        });

        Assert.True(await game.ActivateAsync(you, ability, foe));
        Assert.True(source.IsTapped);
        game.Place(you, "Mountain");
        await game.ResolveAsync();

        Assert.Single(decisions.Entries, entry => entry.Decision.Context.Reason == DecisionReason.CastOffer);
        var announcement = Assert.Single(casts);
        Assert.Same(draw, announcement.Spell.Card);
        Assert.Same(you, announcement.Spell.Controller);
        Assert.Same(foe, draw.Owner);
        Assert.Same(deeper, foe.Zones.Library.CardsView[0]);
        Assert.Contains(bear, foe.Zones.Library.CardsView.TakeLast(2));
        Assert.Contains(secondSpell, foe.Zones.Library.CardsView.TakeLast(2));
        var exile = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile).ToArray();
        Assert.Equal(3, exile.Length);
        Assert.NotNull(exile[0].Simultaneous);
        Assert.All(exile, move => Assert.Equal(exile[0].Simultaneous, move.Simultaneous));

        await game.ResolveAsync();
        Assert.Contains(draw, foe.Zones.Graveyard.CardsView);
    }

    private static TestGame Table(int seats) =>
        NodePilot.Table.New(atLeast: seats, deck: [.. Enumerable.Repeat("Plains", 12)]);

    private static Card PutOnTop(TestGame game, Player player, string name) =>
        PutOnTop(game, player, (Card)game.Game.CreateCard(player, name));

    private static Card PutOnTop(TestGame game, Player player, Card card)
    {
        game.Place(player, card, ZoneType.Library);
        player.Zones.Library.RemoveCard(card);
        player.Zones.Library.InsertCardAt(0, card);
        return card;
    }
}
