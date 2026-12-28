using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Search;

/// <summary>How many colors of mana the bot could spend on a spell (CR 106.1b, 601.2h), for a permanent that counts
/// them as it enters. The colors in its cost are spent anyway; each further one takes the place of one generic mana.</summary>
internal static class PayableColors
{
    /// <summary>The most colors <paramref name="self"/> can pay <paramref name="card"/>'s mana cost with, X announced.</summary>
    public static int Count(Player self, ICard card, int x)
    {
        var cost = ManaCost.Parse(card.ManaCost ?? "").WithX(x);
        var spend = ManaSpendContext.ForProspectiveCast(card, self);
        var colors = 0;
        foreach (var color in ColorChoice.ChoosableColors)
        {
            if (Pips(cost, color) == 0)
            {
                if (cost.PlainGeneric == 0) continue;
                var with = cost.WithGeneric(cost.Generic - 1).Combine(ManaCost.OneOf(color));
                if (!BotPlayerAgent.CanPay(self, with, spend)) continue;
                cost = with;
            }

            colors++;
        }

        return colors;
    }

    private static int Pips(ManaCost cost, ManaColor color) => color switch
    {
        ManaColor.White => cost.White,
        ManaColor.Blue => cost.Blue,
        ManaColor.Black => cost.Black,
        ManaColor.Red => cost.Red,
        _ => cost.Green,
    };
}
