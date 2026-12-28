using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DrawReplacementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NestedDrawsInheritHistoryButTheNextOriginalDrawStartsFresh(int seats)
    {
        using var game = NewGame(seats);
        var replacement = new DrawTwoInstead();
        game.Services.Replacements.Register(replacement);
        var drawn = game.Record<CardDrawnEvent>();

        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(2, replacement.Calls);
        Assert.Equal(4, drawn.Count);
        Assert.Equal(4, game.Alice.CardsDrawnThisTurn);
    }

    private static TestGame NewGame(int seats, int cards = 12)
    {
        var setup = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", cards)]);
        return new TestGame(setup, setup, seats == 4 ? setup : null, dave: seats == 4 ? setup : null);
    }

    private sealed class DrawTwoInstead : IReplacementEffect<DrawCardIntent>
    {
        internal int Calls { get; private set; }
        public bool OneShot => false;
        public object Tag => this;

        public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) => Calls < 4;
        public DrawCardIntent Replace(DrawCardIntent intent, IReadOnlyList<object> history) => intent;

        public async ValueTask<DrawCardIntent?> ReplaceAsync(
            DrawCardIntent intent, IReadOnlyList<object> history, ResolutionContext context)
        {
            Calls++;
            await Fx.DrawCardsAsync(intent.Player, 2, context);
            return null;
        }
    }
}
