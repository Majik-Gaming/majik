using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SpellsYouCastCannotBeCounteredThisTurnCase : RecordCase<EffectDef.SpellsYouCastCannotBeCounteredThisTurn>
{
    protected override EffectDef.SpellsYouCastCannotBeCounteredThisTurn Make() => new(CardType.Creature);

    internal override IEnumerable<object> Different() => [new EffectDef.SpellsYouCastCannotBeCounteredThisTurn(CardType.Artifact)];
}
