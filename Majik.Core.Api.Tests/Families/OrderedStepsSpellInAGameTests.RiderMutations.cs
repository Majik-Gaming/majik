using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACreatureRiderGameRejectsAnAbsentUntapOrAnUntapOfTheWrongCreature(bool missing)
    {
        const string card = "Sudden Spinnerets";
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var line = PrintedLines.Of(row).Single(printed => printed.Number == 1);
        var rider = PermanentRiderObservation.Read(line.Text)!;
        await PlayPermanentRider(card, rider, 2);

        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != card) return definition;
            var face = Assert.Single(definition.Faces);
            var spell = face.Spell!;
            var steps = Assert.IsType<EffectDef.Instructions>(spell.Effect).Steps;
            Assert.IsType<EffectDef.Untap>(steps[2]);
            var another = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
            var effect = new EffectDef.Sequence(missing
                ? Seq.Of(steps[0], steps[1])
                : Seq.Of(steps[0], steps[1], new EffectDef.Untap(another)));
            return new CardDefinition(card, definition.Layout,
                Seq.Of(new FaceDef(face.Printed, face.Abilities, new SpellDef(spell.Targets, effect))), definition.DefinitionKey);
        });

        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => PlayPermanentRider(card, rider, 2));
    }
}
