using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class SacrificeTriggerThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Biotech Specialist", 2, OpponentWordings.TargetOpponent)]
    public async Task OnlyOpponentsOfTheSacrificingControllerCanBeTargeted()
    {
        using var game = new TestGame(carol: new(Deck: ["Forest"]));
        var you = game.Carol;
        game.Place(you, "Biotech Specialist");
        var clue = game.Place(you, TokenFactory.CreateClue(you));
        var activation = Assert.Single(clue.Abilities.OfType<IActivatedAbility>());
        game.SetTurn(you);
        game.AddMana(you, "2");
        game.Script(you).QueueTargets([game.Bob]);

        Assert.True(await game.ActivateAsync(you, activation));
        await game.ResolveAsync();

        var targets = Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, targets.Count);
        Assert.Contains(game.Alice, targets);
        Assert.Contains(game.Bob, targets);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(20, you.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Popular Egotist", 2, OpponentWordings.TargetOpponent)]
    public async Task TheEgotistsOwnSacrificeDrainsOnlyTheChosenThirdSeat()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Popular Egotist");
        var paid = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");
        game.Script(game.Alice).QueueTargets([game.Carol]);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, paid.Zone);
        await game.ResolveAsync();

        var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, targets.Count);
        Assert.Contains(game.Bob, targets);
        Assert.Contains(game.Carol, targets);
        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
        Assert.True(source.IsTapped);
        Assert.True(source.HasEffectiveKeyword("Indestructible"));
    }

    [Fact]
    [ThreeSeatProof("Moonstone Eulogist", 2, OpponentWordings.AnOpponent)]
    public async Task ADeathOnEitherOpposingSideCreatesBlood()
    {
        using var game = new TestGame(carol: new());
        var you = game.Carol;
        game.Place(you, "Moonstone Eulogist");
        game.SetTurn(you);
        foreach (var owner in new[] { you, game.Alice, game.Bob })
        {
            var bear = game.Place(owner, "Grizzly Bears");
            var shock = game.Place(you, "Shock", ZoneType.Hand);
            game.AddMana(you, "R");
            Assert.True(await game.CastAsync(you, shock, bear));
            await game.ResolveAsync();
        }

        Assert.Equal(2, you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(CardSubtype.Blood)));
    }
}
