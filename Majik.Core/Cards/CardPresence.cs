using System.Runtime.CompilerServices;

namespace Majik.Core.Cards;

public static class CardPresence
{
    extension(ICard card)
    {
        /// <inheritdoc cref="Card.IsPresentOnBattlefield"/>
        public bool IsPresentOnBattlefield
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => card is Card { IsPresentOnBattlefield: true };
        }
    }
}
