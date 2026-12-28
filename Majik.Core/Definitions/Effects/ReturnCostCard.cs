using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7j, 603.7c: return the exact public object created by a sacrifice paid for this ability.</summary>
    public sealed record ReturnCostCard(ReturnTime When, ReturnedUnder Under) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var paid = resolution.SacrificePaymentObject;
            // CR 400.2, 400.7j: a move to a hidden zone does not establish a referent.
            var zone = paid?.Destination is ZoneType.Graveyard or ZoneType.Exile or ZoneType.Command
                ? paid.Destination.Value : ZoneType.None;
            var card = zone != ZoneType.None && paid?.Result is { } result
                ? context.Controller.Game?.TryGet(result) : null;
            var about = card is null ? About.NoObject : About.Objects(card);
            if (When == ReturnTime.Now)
                return ExileAndReturn.ReturnTracked(about, resolution, zone, Under, false, null);

            if (context.SourceCard is { } source)
            {
                var program = new TriggerProgram.NextEndStepCostReturnProgram(LogicalClockScope.Current.NextTimestamp(), zone, Under);
                ExileAndReturn.ScheduleReturn(program, about, source, resolution);
            }
            return ValueTask.CompletedTask;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReturnCostCard(ReturnTime.{When}, ReturnedUnder.{Under})";
    }
}
