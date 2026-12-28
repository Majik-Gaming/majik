using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    internal enum TurnFact { Attackers, CreatureDeaths, Departures, OpponentLifeLost, LifeGained, SpellsCast, OtherSpellsCast }

    /// <summary>Read only the existing turn record (CR 508.1, 700.4, 601.2i, 119.3).</summary>
    internal sealed record TurnCount(TurnFact Fact, SpellColors OtherColor = SpellColors.None) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => Count(context.Controller, context.SourceCard?.Ref);
        internal override int For(Player you) => Count(you, null);
        internal override int OnSource(Permanent source, Player you) => Count(you, source.Ref);

        internal int Count(Player you, ObjectRef? source)
        {
            if (you.Game is not { } game) return 0;
            var turn = game.Services.TurnState;
            return Fact switch
            {
                TurnFact.Attackers => turn.CreaturesDeclaredAsAttackersBy(you),
                TurnFact.CreatureDeaths => turn.CreaturesDiedThisTurn,
                TurnFact.Departures => turn.PermanentsLeftByController(you),
                TurnFact.OpponentLifeLost => game.Players.Where(p => game.AreOpponents(you.Id, p.Id)).Sum(p => p.LifeLostThisTurn),
                TurnFact.LifeGained => you.LifeGainedThisTurn,
                TurnFact.SpellsCast when OtherColor != SpellColors.None => turn.SpellsCast.Count(
                    cast => cast.Caster == you.Id && cast.Spell != source && (cast.Colors & OtherColor) != 0),
                TurnFact.SpellsCast => turn.SpellsCastByPlayer(you),
                TurnFact.OtherSpellsCast => turn.SpellsCast.Count(cast => cast.Spell != source),
                _ => throw new ArgumentOutOfRangeException(nameof(Fact)),
            };
        }

        internal override string? CountedNoun(bool plural) => Fact switch
        {
            TurnFact.CreatureDeaths => plural ? "creatures that died this turn" : "creature that died this turn",
            TurnFact.OtherSpellsCast => plural ? "other spells cast this turn" : "other spell cast this turn",
            _ => null,
        };

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var color = OtherColor == SpellColors.None ? ""
                : writer.Using("Majik.Core.Game", $", SpellColors.{OtherColor}");
            return $"new QuantityDef.TurnCount(QuantityDef.TurnFact.{Fact}{color})";
        }
    }

    internal enum CastFact { Kicks, ManaColors, ManaSpent, MostManaOfAColor, CastFromYourHand }

    /// <summary>CR 400.7d, 601.2h, 702.33d–e and 707.10. Kicker decisions survive copying a spell, but mana was
    /// spent only on the original. These stamps belong to the spell that became this permanent.</summary>
    internal sealed record CastCount(CastFact Fact, ManaColor? Color = null, string? LinkedCardName = null) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => context.SourceCard is { } source
            ? Count(context.SourceView.Cast, source, context.Controller) : 0;

        internal override int OnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            entry.FromZone == ZoneType.Stack ? OnSource(source, you) : 0;

        internal override int OnSource(Permanent source, Player you) => Count(source.CastOfThisObject, source, you);

        internal override bool NeedsCastValues => true;

        internal int Count(CastStamps cast, Card source, Player you) => Fact switch
        {
            CastFact.Kicks => LinkedCardName is not null && LinkedCardName != source.PrintedName
                ? 0 : Math.Max(cast.TimesKicked, cast.WasKicked ? 1 : 0),
            CastFact.ManaColors => cast.ManaSpent.DistinctColors.Count,
            CastFact.MostManaOfAColor => cast.ManaSpent.MostOfAColor,
            CastFact.ManaSpent when Color is { } color => cast.ManaSpent.OfColor(color),
            CastFact.ManaSpent => cast.ManaSpent.Total,
            // CR 400.3: a card in a hand is in its owner's hand. A permission to cast from someone else's hand
            // does not satisfy "you cast it from your hand."
            CastFact.CastFromYourHand => cast.WasCastFromHand && cast.CasterSeatId == you.Id && source.Owner?.Id == you.Id ? 1 : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(Fact)),
        };

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var color = Color is { } mana ? writer.Using("Majik.Core.ValueObjects", $", ManaColor.{mana}") : "";
            var linked = LinkedCardName is { } name ? $", LinkedCardName: {writer.Self(name)}" : "";
            return $"new QuantityDef.CastCount(QuantityDef.CastFact.{Fact}{color}{linked})";
        }
    }
}
