using Majik.Core.Definitions;
using Majik.Core.CardText.Families;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DoubleCountersSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            const string chief = "Chief Miles O'Brien";
            const string chiefCitation = "family:triggered(watched-event;Seek out — Whenever you draw your second card each turn^ "
                + "double the number of each kind of counter on target artifact or creature you control.)";
            var triggered = RequiredCard.Definition(chief).Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single().Effect;
            const string vorel = "Vorel of the Hull Clade";
            const string vorelCitation = "family:double-counters-activation(double-counters;{G}{U}%2C {T}: "
                + "Double the number of each kind of counter on target artifact%2C creature%2C or land.)";
            var activated = RequiredCard.Definition(vorel).Faces[0].Abilities.OfType<ActivatedAbilityDef>().Single().Effect;

            const string growth = "Growth Curve";
            const string growthCitation = "family:spell-instruction(double-counters;put a +1/+1 counter on target creature you control%2C "
                + "then double the number of +1/+1 counters on that creature)";
            var spell = (EffectDef.Instructions)RequiredCard.Definition(growth).Faces[0].Spell!.Effect;
            const string helper = "Vorinclex, Monstrous Raider";

            foreach (var property in new[] { "counter replacement", "current counters" })
            {
                yield return new(new("triggered", "permanent/counter doubling", property, ReadTime.Resolve),
                    chief, chiefCitation, "ability[0].Effect", triggered, typeof(DoubleCountersLifecycleTests),
                    nameof(DoubleCountersLifecycleTests.VorinclexDoublesTheCountersChiefMilesOBrienAdds), [], [helper]);
                yield return new(new(DoubleCountersActivationFamily.FamilyName, "permanent/counter doubling", property, ReadTime.Resolve),
                    vorel, vorelCitation, "ability[0].Effect", activated, typeof(DoubleCountersActivationInAGameTests),
                    nameof(DoubleCountersActivationInAGameTests.EveryCardDoublesItsRecipients), [vorel], [helper]);
                yield return new(new(InstructionSpellFamily.FamilyName, "permanent/counter doubling", property, ReadTime.Resolve),
                    growth, growthCitation, "spell.Effect.Steps[1]", spell.Steps[1], typeof(DoubleCountersCastingTests),
                    nameof(DoubleCountersCastingTests.TheNextInstructionReadsTheCountersAfterPlacement), [4], [helper]);
            }
        }
    }

}
