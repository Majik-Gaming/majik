using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 601.2i, 603.2, 607.2d. The controller of this object casts a spell
    /// with the creature type chosen by its linked as-enters ability.</summary>
    internal sealed record SpellCastOfChosenCreatureType : TriggerDef
    {
        internal override string Words => "you cast a spell of the chosen type";
        internal override IEnumerable<LinkDef> Links => [new LinkDef.Chosen(ChoiceSlot.CreatureType)];

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<SpellCastEvent>((cast, ability) =>
            {
                if (cast.Spell is not Spell { IsCopy: false, Card: Card { Zone: ZoneType.Stack } card, SourceObject: { } occurrence } spell
                    || card.Ref != occurrence || ability is not TriggeredAbility trigger
                    || !ReferenceEquals(spell.Controller, Triggers.You(trigger, builtFor))
                    || source is not Card { Zone: ZoneType.Battlefield, ChoicesMade: { CreatureType: { } name } choice }
                    || choice.CreatureTypeCopyEffect != trigger.CopyEffect
                    || CreatureTypes.ToSubtype(name) is not { } subtype || !CurrentCharacteristics.HasSubtype(card, subtype))
                    return false;

                if (trigger.Program is TriggerProgram.FrameProgram { Frame.CopiesTriggeringCast: true })
                {
                    // CR 608.2h, 707.10. Keep the cast occurrence even if that card
                    // leaves the stack and becomes a different spell before this resolves.
                    SpellCopier.RetainCast(spell);
                    trigger.SetTriggeringCastSpell(spell);
                }
                return true;
            });
    }
}
