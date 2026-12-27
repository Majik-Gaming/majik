using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class BorrowCreatureThreeSeatTests
{
    private const string Spell = "Act of Aggression";

    [Fact]
    [ThreeSeatProof(Spell, 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentCanBeTargetedAndOnlyTheChosenCreatureIsBorrowed()
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        Fx.Tap(second, game.Carol);
        var card = game.Place(game.Alice, Spell, ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");

        Assert.True(await game.CastAsync(game.Alice, card, second));
        var candidates = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(first, candidates);
        Assert.Contains(second, candidates);
        Assert.DoesNotContain(own, candidates);
        await game.ResolveAsync();

        Assert.Same(game.Bob, first.Controller);
        Assert.Same(game.Alice, second.Controller);
        Assert.False(second.IsTapped);
        Assert.True(second.HasEffectiveKeyword("Haste"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Carol, second.Controller);
        Assert.False(second.HasEffectiveKeyword("Haste"));
    }
}
