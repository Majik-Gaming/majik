using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EntersAsCopyDefCase : FrameCase<EntersAsCopyDef>
{
    protected override EntersAsCopyDef Make() => new("Fixture Clone", ZoneType.Battlefield, CopyFrom.Anyone,
        Seq.Of(new CopyKind(CardType.Creature)), new CopyExceptionsDef(AddKeywords: Seq.Of("Flying")));

    internal override IEnumerable<object> Different()
    {
        var copy = Make();
        return
        [
            copy with { Origin = "Another Clone" },
            copy with { Zone = ZoneType.Graveyard },
            copy with { From = CopyFrom.You },
            new EntersAsCopyDef(copy.Origin, copy.Zone, copy.From, Seq.Of(new CopyKind(CardType.Artifact)), copy.Except),
            copy with { Except = null },
            copy with { EntersTapped = true },
        ];
    }

    internal override IEnumerable<RefusedDefinition> Refused() =>
        [Refuse(() => new EntersAsCopyDef("Fixture Clone", ZoneType.Battlefield, CopyFrom.Anyone, default))];

    protected override Shown<BuiltAbility> Built(EntersAsCopyDef frame) =>
        Shown<BuiltAbility>.Nothing("CR 614.12: the entry choice is registered as a replacement");

    protected override Shown<CopySighting> OnACopy(EntersAsCopyDef frame) =>
        Shown<CopySighting>.Nothing("CR 707.2: the copied entry choice registers its own replacement, counted by Replacements");

    protected override int Replacements(EntersAsCopyDef frame) => 1;
}
