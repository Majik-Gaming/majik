using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in StationSymbolDef (CR 722).</summary>
internal static class StationSymbolDefCases
{
    internal sealed class StationSymbolDefCase : FrameCase<StationSymbolDef>
    {
        // CR 707.2: the symbols are copiable, so a copy has each gated ability and the creature symbol.
        private static readonly CopyReading Gated = new("what it has under its station symbols",
            (copy, _) => copy.Abilities.SelectMany<IAbility, object?>(ability => ability switch
            {
                ConditionalSelfGrant { ChargeThreshold: { } at } => [at],
                StationCreatureMarker marker => [marker.Counters],
                _ => [],
            }));

        protected override StationSymbolDef Make() =>
            new(8, Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying")), new StationCreature(4, 4));

        // CR 722.2: the creature symbol's static ability, then each ability under the symbol, gated on the counters.
        protected override Shown<BuiltAbility> Built(StationSymbolDef frame)
        {
            var parts = new List<BuiltAbility>();
            if (frame.Creature is { } creature)
                parts.Add(BuiltAbility.Of<StationCreatureMarker>(m => (m.Counters, m.Power), (frame.Counters, creature.Power)));
            parts.AddRange(frame.Abilities.Select(_ =>
                BuiltAbility.Of<ConditionalSelfGrant>(grant => grant.ChargeThreshold, (int?)frame.Counters)));
            return Shown<BuiltAbility>.Of([.. parts]);
        }

        protected override Shown<CopySighting> OnACopy(StationSymbolDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(Gated,
                [.. Enumerable.Repeat((object?)frame.Counters, frame.Abilities.Count + (frame.Creature is null ? 0 : 1))]));
    }
}
