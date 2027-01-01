using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    internal enum TurnFact
    {
        CreatureDeaths, YourCreatureDeaths, Departures, OpponentLifeLost, SpellsCast, OtherSpellsCast,
        Attackers, YourAttackers, CardsDrawn, CardsDiscarded, InstantOrSorcerySpellsCast, NoncreatureSpellsCast, YourLifeLost, CreatureSpellsCast, HistoricSpellsCast,
        ArtifactsPutIntoGraveyards, AllLifeLost, RecipientsLifeLost,
    }

    /// <summary>Read only the existing turn record (CR 700.4, 601.2i, 119.3). Life gained is <see cref="LifeGainedThisTurn"/>;
    /// attackers are <see cref="ConditionDef.YouAttackedWithAtLeast"/>.</summary>
    internal sealed record TurnCount(TurnFact Fact, SpellColors OtherColor = SpellColors.None) : QuantityDef
    {
        internal const string YourLifeLostWords = "the life you've lost this turn";
        internal const string RecipientsLifeLostWords = "the life they lost this turn";
        internal const string AllLifeLostWords = "the total life lost by all players this turn";

        internal override string? CountValueWords => Fact switch
        {
            TurnFact.YourLifeLost => YourLifeLostWords,
            TurnFact.RecipientsLifeLost => RecipientsLifeLostWords,
            TurnFact.AllLifeLost => AllLifeLostWords,
            _ => null,
        };

        internal override int Evaluate(EffectContext context) =>
            Count(context.Controller, context.SourceCard?.Ref, context.Resolution.Game?.TurnState);
        internal override bool CanReadForPlayer => true;
        internal override ObjectFilter AtLeastForPlayer(int minimum) => new ObjectFilter.TurnCountAtLeast(this, minimum);
        internal override int For(Player you) => Count(you, null);
        internal override int OnSource(Permanent source, Player you) => Count(you, source.Ref);

        internal int Count(Player you, ObjectRef? source, TurnState? currentTurn = null)
        {
            if (you.Game is not { } game) return 0;
            var turn = currentTurn ?? game.Services.TurnState;
            return Fact switch
            {
                TurnFact.CreatureDeaths => turn.CreaturesDiedThisTurn,
                TurnFact.ArtifactsPutIntoGraveyards => turn.ArtifactsPutIntoGraveyardsThisTurn,
                TurnFact.YourCreatureDeaths => turn.CreaturesDiedByController(you),
                TurnFact.Attackers => turn.DistinctCreaturesDeclaredAsAttackers(),
                TurnFact.YourAttackers => turn.CreaturesDeclaredAsAttackersBy(you),
                TurnFact.CardsDrawn => turn.CardsDrawnByPlayer(you),
                TurnFact.CardsDiscarded => turn.DiscardsByPlayer(you),
                TurnFact.InstantOrSorcerySpellsCast => turn.InstantOrSorcerySpellsCastByPlayer(you),
                TurnFact.NoncreatureSpellsCast => turn.NoncreatureSpellsCastByPlayer(you),
                TurnFact.CreatureSpellsCast => turn.SpellsCastByPlayer(you) - turn.NoncreatureSpellsCastByPlayer(you),
                TurnFact.HistoricSpellsCast => turn.HistoricSpellsCastByPlayer(you),
                TurnFact.Departures => turn.PermanentsLeftByController(you),
                // Life already lost this turn still counts after an opponent leaves (CR 800.4i).
                TurnFact.YourLifeLost or TurnFact.RecipientsLifeLost => you.LifeLostThisTurn,
                TurnFact.AllLifeLost => game.PlayersAsSetUp.Sum(p => p.LifeLostThisTurn),
                TurnFact.OpponentLifeLost => game.Players.Where(p => game.AreOpponents(you.Id, p.Id)).Sum(p => p.LifeLostThisTurn),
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
            TurnFact.ArtifactsPutIntoGraveyards => plural
                ? "artifacts that were put into graveyards from the battlefield this turn"
                : "artifact that was put into a graveyard from the battlefield this turn",
            TurnFact.OtherSpellsCast => plural ? "other spells cast this turn" : "other spell cast this turn",
            TurnFact.Attackers => plural ? "creatures that attacked this turn" : "creature that attacked this turn",
            TurnFact.YourAttackers => plural ? "creatures you attacked with this turn" : "creature you attacked with this turn",
            TurnFact.CardsDrawn => plural ? "cards you've drawn this turn" : "card you've drawn this turn",
            TurnFact.CardsDiscarded => plural ? "cards you've cycled or discarded this turn" : "card you've cycled or discarded this turn",
            TurnFact.InstantOrSorcerySpellsCast => plural ? "instant and sorcery spells you've cast this turn"
                : "instant and sorcery spell you've cast this turn",
            _ => null,
        };

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var color = OtherColor == SpellColors.None ? ""
                : writer.Using("Majik.Core.Game", $", SpellColors.{OtherColor}");
            return $"new QuantityDef.TurnCount(QuantityDef.TurnFact.{Fact}{color})";
        }
    }

    internal enum CastFact { Kicks, CastFromYourHand }

    /// <summary>CR 400.7d, 702.33d–e and 707.10. Kicker decisions survive copying a spell. These stamps belong to the
    /// spell that became this permanent. What was paid for it is <see cref="CastManaSpent"/>.</summary>
    internal sealed record CastCount(CastFact Fact, string? LinkedCardName = null) : QuantityDef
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
            // CR 400.3: a card in a hand is in its owner's hand. A permission to cast from someone else's hand
            // does not satisfy "you cast it from your hand."
            CastFact.CastFromYourHand => cast.WasCastFromHand && cast.CasterSeatId == you.Id && source.Owner?.Id == you.Id ? 1 : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(Fact)),
        };

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            var linked = LinkedCardName is { } name ? $", LinkedCardName: {writer.Self(name)}" : "";
            return $"new QuantityDef.CastCount(QuantityDef.CastFact.{Fact}{linked})";
        }
    }
}
