using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 704.5b. Hold an unsafe draw, whether the count is printed or set by the payment.</summary>
internal sealed class HoldDrawThatDecks() : CastHold(145)
{
    // CR 121.4, 614.11 — drawing cards and losing life does not help if a mandatory draw loses the game.
    internal static bool DrawsOut(EffectDef? effect, Player self) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, EffectDef.LoseLife { Who: LifeLosers.You }],
        } && draws.Value > self.Zones.Library.Count
            && PairedDrawPolicy.Expected(self, draws.Value) > self.Zones.Library.Count
            && self.Replacements?.SavesFromEmptyLibrary(self) != true;

    internal static bool NamedDrawLeavesTooFew(EffectDef? effect, GameContext game, ICard card) =>
        card is Card spell && effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.Fixed first },
                EffectDef.Draw { Count: QuantityDef.InView { CountsNamedGraveyardCards: true } later }],
        } && PairedDrawPolicy.Expected(game.Self, first.Value + later.ForCast(game.Self, spell))
            > CastManaDrawPolicy.DrawsLeft(game, game.Self);

    // CR 608.2h: the board can still change, but the bot uses the current greatest mana value
    // to avoid paying for a draw of zero or drawing through its next draw step.
    internal static bool GreatestManaDrawIsUnwise(EffectDef? effect, GameContext game, ICard card) =>
        effect is EffectDef.Draw { Count: QuantityDef.InView { Expression: Quantity.GreatestManaValueOf } amount }
        && AmountForecast.For(amount, game.Self, card as Card) is int count
        && (count <= 0 || PairedDrawPolicy.Expected(game.Self, count) > CastManaDrawPolicy.DrawsLeft(game, game.Self));

    // CR 603.6a, 608.2h, 704.5b. Count a mandatory entry draw with the entrant included
    // where it qualifies. A draw of zero needs no room in the library.
    internal static bool EntryDrawLeavesTooFew(GameContext game, ICard card)
    {
        var abilities = card.Abilities;
        var draws = 0;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility
                { MandatoryEntryEffect: EffectDef.Draw draw, Definition.If: null, TargetRequests.Count: 0 }) continue;
            var count = draw.Count is QuantityDef.Scaled scaled ? scaled.Inner : draw.Count;
            if (count is not QuantityDef.InView { Expression: Quantity.CountOf }) continue;
            var probe = new LibraryTakeProbe(game.Self, card, 0, game, []) { Entering = true };
            draws += draw.CardsTakenFromLibrary(probe, game.Self);
        }
        return draws > 0 && PairedDrawPolicy.Expected(game.Self, draws) > CastManaDrawPolicy.DrawsLeft(game, game.Self);
    }

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (EntryDrawLeavesTooFew(cast.Game, cast.Card)) return true;
        if (cast.Definition is not { } printed) return false;
        if (DrawsOut(printed.Effect, cast.Self) || NamedDrawLeavesTooFew(printed.Effect, cast.Game, cast.Card)
            || GreatestManaDrawIsUnwise(printed.Effect, cast.Game, cast.Card)) return true;
        if (!CastManaDrawForecast.Reads(printed.Effect)) return false;
        var forecast = CastManaDrawForecast.BeforePayment(printed, cast.Game, cast.Self, cast.Card, free: false,
            cast.Alternative, cast.Additional);
        return forecast?.Effect is EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, _] }
            && draws.Value > CastManaDrawPolicy.DrawsLeft(cast.Game, cast.Self);
    }
}
