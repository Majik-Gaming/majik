using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.50b, 701.50d. A single action for the permanent the ability named.</summary>
    internal sealed record ConniveSelf(int Amount) : EffectDef
    {
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            ReferenceEquals(probe.Controller, player) ? Amount : 0;

        internal override ValueTask Resolve(EffectContext context) =>
            context.Source is { } self
                ? Fx.ConniveAsync(self, self.ObjectMeant(context.Resolution.SourceObject), Amount, context.Resolution)
                : ValueTask.CompletedTask;
    }
}
