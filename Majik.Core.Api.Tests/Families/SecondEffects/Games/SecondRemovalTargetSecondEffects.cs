using Majik.Core.CardData;
using Majik.Core.CardText.Families;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SecondRemovalTargetSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games
    {
        get
        {
            var family = new InstructionSpellFamily();
            var source = EmbeddedCardRepository.Shared.GetByName(SecondRemovalTargetInAGameTests.Dust)!;
            var reading = family.Read(source, source.OracleText!)!;
            yield return new(new("spell-instruction", "cast condition", "caster's own main phase", ReadTime.Resolve),
                source.Name, family.Cite(reading), "spell.Effect", family.DefineSpell(reading)!.Effect,
                typeof(SecondRemovalTargetInAGameTests),
                nameof(SecondRemovalTargetInAGameTests.TheSecondChoiceFollowsTheFirstDepartureAndBothRingsTrigger),
                [4, true], ["Oblivion Ring"]);
        }
    }
}
