using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

internal sealed class CreatureTypeChoiceSource : IAbilitySourceWriter
{
    private static readonly AsEntersChoiceDef Choice = new();

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Choice ? new AbilitySourceCall("WithAbility(new AsEntersChoiceDef())") : null;
}
