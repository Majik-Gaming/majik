using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Spells;

namespace Majik.Core.Definitions;

/// <summary>
/// What happens when mana a printed line adds is spent (CR 106.6a): "When that mana is spent to cast a creature spell
/// that shares a creature type with your commander, scry 1." It is the data of one rider of a <see cref="TapManaDef"/>,
/// and every unit of mana the line makes carries it (<see cref="ManaUnit.Rider"/>). A case that says "when" is a delayed
/// ability that triggers for each unit of mana spent on a spell its words name, is put on the stack above that spell
/// once it is cast, and is controlled by the player who spent the mana, with the object that made it as its source
/// (CR 603.7a, 113.7a). The scope of the spell and the effect are the two things a case says: another line of the shape
/// ("... to cast a red instant or sorcery spell, copy that spell") is another case, built from
/// <see cref="ManaRider.WhenCast"/>. A case that says "if" can instead modify the committed spell directly (CR 601.2i).
/// </summary>
public abstract record ManaRiderDef : IDefinitionData
{
    private protected ManaRiderDef() { }

    /// <summary>The rider for the mana <paramref name="source"/> makes, as <see cref="ManaAbility.Rider"/>.</summary>
    internal abstract ManaRider Build(Permanent source);

    /// <summary>"and that spell can't be countered" (CR 106.6, 701.6): the spell this mana pays for is marked as it
    /// is cast. The mana's restriction says which spells that can be.</summary>
    public sealed record SpellCantBeCountered : ManaRiderDef
    {
        internal override ManaRider Build(Permanent source) => ManaRider.SpellCantBeCountered;
    }

    /// <summary>CR 106.6, 400.7a, 702.10. The paid creature spell gains haste until end of turn, with an optional
    /// subtype qualification.</summary>
    public sealed record HasteForCreatureSubtype(CardSubtype? Subtype = null) : ManaRiderDef
    {
        internal override ManaRider Build(Permanent source)
        {
            if (Subtype is { } required && !CreatureTypes.IsCreatureType(required))
                throw new ArgumentException("The mana rider requires a creature type.", nameof(Subtype));

            CostSpellFilter spellFilter = Subtype is { } subtype
                ? CostSpellFilter.CreatureOfSubtype(subtype) : new CostSpellFilter.Type(CardType.Creature);
            var words = Subtype is null ? "if any of that mana is spent on a creature spell"
                : $"if that mana is spent on {CardText.LineText.Article(Subtype.ToString()!)} {Subtype} creature spell";
            return ManaRider.AsCast(words + ", it gains haste until end of turn", spellFilter, static spell =>
                {
                    if (spell.Card is not Permanent permanent || spell.Controller.Game?.Services.Effects is not { } effects) return;
                    EffectDef.GrantKeywords.GrantToCommittedSpell(effects, permanent, "Haste");
                });
        }
    }

    /// <summary>"When that mana is spent to cast a creature spell that shares a creature type with your commander,
    /// scry N." (CR 106.6a, 903.3, 205.3m, 702.124e, 701.22). The commander is one the player who casts the spell began
    /// the game with, either of two partners (CR 702.124e), read as the spell is cast, wherever that commander is: a
    /// changeling has every creature type in every zone (CR 702.73a). A spell that is not a creature spell triggers
    /// nothing, whatever creature type it has (CR 109.2).</summary>
    public sealed record ScryWhenCreatureSharesType(int Count) : ManaRiderDef
    {
        internal override ManaRider Build(Permanent source)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Count);
            var scry = Count;
            var description = $"when that mana is spent to cast a creature spell that shares a creature type with your commander, scry {scry}";
            return ManaRider.WhenCast(description, SharesATypeWithItsCastersCommander, spell =>
            {
                var you = spell.Controller;
                // CR 603.7e — its controller is fixed: another player may control the source by now.
                return new DelayedTriggeredAbility(source, you, Triggers.Never(), About.NoObject,
                    effects: [new Effect($"scry {scry}", async ctx => await ScryAction.RunAsync(you, scry, ctx).ConfigureAwait(false))]);
            });
        }

        private static bool SharesATypeWithItsCastersCommander(ISpell spell)
        {
            if (!CurrentCharacteristics.HasType(spell.Card, CardType.Creature)) return false;
            if (spell.Controller.Game is not { } game) return false;
            foreach (var commander in game.CommanderCardsForEffects(spell.Controller))
                if (CreatureTypes.Share(commander, spell.Card)) return true;
            // The commander itself, before it is cast: a payment asks of the face it would be (CR 712.6a), which is
            // in no zone yet.
            return game.Commanders.Of(spell.Card) is { } own && own.Owner == spell.Controller.Id
                && CurrentCharacteristics.Subtypes(spell.Card).Any(CreatureTypes.IsCreatureType);
        }
    }
}
