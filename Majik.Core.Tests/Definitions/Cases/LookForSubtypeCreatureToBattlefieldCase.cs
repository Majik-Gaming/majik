using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookForSubtypeCreatureToBattlefieldCase : RecordCase<EffectDef.LookForSubtypeCreatureToBattlefield>
{
    protected override EffectDef.LookForSubtypeCreatureToBattlefield Make() => new(8, CardSubtype.Dragon);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.LookForSubtypeCreatureToBattlefield(7, CardSubtype.Dragon),
         new EffectDef.LookForSubtypeCreatureToBattlefield(8, CardSubtype.Dinosaur),
         new EffectDef.LookForSubtypeCreatureToBattlefield(8, Seq.Of(CardSubtype.Dragon, CardSubtype.Warrior))];
}
