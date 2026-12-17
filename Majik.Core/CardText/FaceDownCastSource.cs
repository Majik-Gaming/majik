using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The C# of a <see cref="FaceDownCastDef"/> in a generated definition. No line family reads a face-down keyword yet;
/// the morph family (#5981) takes this writer over and this type goes.
/// </summary>
internal sealed class FaceDownCastSource : IAbilitySourceWriter
{
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is FaceDownCastDef frame
            ? new AbilitySourceCall($"WithAbility(new FaceDownCastDef(FaceDownKind.{frame.Kind}, "
                + $"new CostDef.Mana({DefinitionLiterals.Literal(frame.TurnUpCost.Cost)})))")
            : null;
}
