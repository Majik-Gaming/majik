using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OpponentExileCastThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Lieutenant Nyota Uhura", 1, OpponentWordings.TargetOpponent)]
    [Trait("ReleaseCohort", "check")]
    public async Task TheChosenOpponentSuppliesTheSpellWhileTheOtherLibraryStaysPut()
    {
        using var game = new TestGame(bob: new(Deck: ["Divination"]), carol: new(Deck: ["Opt"]));
        var source = game.Place(game.Alice, "Lieutenant Nyota Uhura");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var bobTop = Assert.Single(game.Bob.Zones.Library.CardsView);
        var carolTop = Assert.Single(game.Carol.Zones.Library.CardsView);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Forest");
        game.AddMana(game.Alice, "4");
        var decisions = game.Script(game.Alice);
        decisions.QueueChoice(options => [Assert.Single(options)]);
        var casts = game.Record<SpellCastEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, ability, game.Carol));
        var candidates = Assert.Single(decisions.TargetRequestsSeen).LegalCandidates;
        Assert.Contains(game.Bob, candidates);
        Assert.Contains(game.Carol, candidates);
        Assert.DoesNotContain(game.Alice, candidates);

        await game.ResolveAsync();

        Assert.Same(bobTop, Assert.Single(game.Bob.Zones.Library.CardsView));
        Assert.Same(carolTop, Assert.Single(casts).Spell.Card);
        Assert.Same(game.Alice, Assert.Single(casts).Spell.Controller);
        Assert.Same(carolTop, Assert.Single(game.Carol.Zones.Graveyard.CardsView));
    }
}
