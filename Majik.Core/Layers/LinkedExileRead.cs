using Majik.Core.Cards;
namespace Majik.Core.Layers;

/// <summary>CR 607.2a — what a static ability reads about the cards its source exiled, as their rows of the view say:
/// their values in exile, a characteristic-defining ability's included (CR 604.3).</summary>
internal static class LinkedExileRead
{
    /// <summary>The last card exiled with <paramref name="holder"/> and still in exile that
    /// <paramref name="card"/> picks; null when none does.</summary>
    public static ObjectRef? Last(EffectScope scope, BoardObject holder, Targeting.ObjectFilter card)
    {
        for (var i = holder.ExiledWithIt.Length - 1; i >= 0; i--)
        {
            var index = scope.View.Board.IndexOf(holder.ExiledWithIt[i]);
            if (index >= 0 && card.MatchesCurrent(scope, scope.View.Board.Objects[index], scope.View.Row(index)))
                return holder.ExiledWithIt[i];
        }

        return null;
    }
}
