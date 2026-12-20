using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ArastaThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Arasta of the Endless Web", 2, OpponentWordings.AnOpponent)]
    public async Task ASpellFromEachOpponentCreatesItsOwnSpiderForTheThirdSeat()
    {
        using var game = new TestGame(carol: new());
        var arasta = (Permanent)game.Place(game.Carol, "Arasta of the Endless Web");
        await Cast(game.Alice, "Lightning Bolt", "R", [game.Alice]);
        Assert.Single(Spiders());
        await Cast(game.Bob, "Rampant Growth", "1G", []);
        Assert.Collection(Spiders(), AssertSpider, AssertSpider);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        async Task Cast(Majik.Core.Players.Player caster, string name, string mana, object[] targets)
        {
            game.SetTurn(caster);
            var spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, mana);
            Assert.True(await game.CastAsync(caster, spell, targets));
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
            Assert.Equal(arasta.Ref, firing.SourceObject);
            Assert.Same(game.Carol, firing.Controller);
            await game.ResolveAsync();
        }

        Permanent[] Spiders() => game.Carol.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();

        void AssertSpider(Permanent spider)
        {
            Assert.Same(game.Carol, spider.Owner);
            Assert.Same(game.Carol, spider.Controller);
            Assert.Equal(CardSubtype.Spider, Assert.Single(spider.GetEffectiveSubtypes()));
            Assert.Equal(ManaColor.Green, Assert.Single(spider.GetEffectiveColors()));
            Assert.Equal((1, 2), (spider.GetEffectivePower(), spider.GetEffectiveToughness()));
            Assert.True(spider.HasEffectiveKeyword("Reach"));
        }
    }
}