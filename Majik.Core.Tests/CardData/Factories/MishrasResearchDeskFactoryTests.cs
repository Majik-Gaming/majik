using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public class MishrasResearchDeskFactoryTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PaidActivationSacrificesTheDeskAndGrantsOnlyTheChosenCard(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var desk = game.Place(you, "Mishra's Research Desk");
        Assert.True(desk.HasType(CardType.Artifact));
        Assert.Equal("{1}", desk.ManaCost);
        var impulse = Assert.Single(desk.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.ActivatedFrom is null);
        Assert.Empty(impulse.TargetRequests);
        var cards = Enumerable.Range(0, count).Select(_ => game.Place(you, "Lightning Bolt", ZoneType.Library)).ToArray();
        var chosen = cards.LastOrDefault();
        if (chosen is not null)
            game.Script(you).QueueFromRevealed((shown, legal) =>
            {
                Assert.Equal(count, shown.Count);
                Assert.All(shown, card => Assert.Equal(ZoneType.Exile, card.Zone));
                Assert.Contains(chosen, legal);
                return chosen;
            });
        game.SetTurn(game.Bob, StepStateType.End);
        Assert.False(await game.ActivateAsync(you, impulse));
        game.AddMana(you, "1");

        Assert.True(await game.ActivateAsync(you, impulse));
        Assert.Equal(ZoneType.Graveyard, desk.Zone);
        await game.ResolveAsync();

        Assert.True(you.IsInGame);
        Assert.All(cards, card =>
        {
            Assert.Equal(ZoneType.Exile, card.Zone);
            Assert.Same(card == chosen ? you : null, card.RuntimeExileCastAllowedCaster);
        });
        if (chosen is not null)
            Assert.Equal(ExilePlayExpiry.EndOfYourNextTurn, chosen.RuntimeExilePlayWindow?.Expiry);
    }
}
