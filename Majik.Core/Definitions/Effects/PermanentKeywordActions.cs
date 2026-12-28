using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    // CR 603.2. Keep the ordinal in the frame so a fork can rebuild the same trigger.
    internal sealed record NthSpellEachTurn(int Ordinal) : TriggerDef
    {
        internal override string Words => Ordinal == 2
            ? "a player casts their second spell each turn"
            : $"a player casts spell {Ordinal} this turn";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            Triggers.OnAnyPlayerCastsTheirNthSpellEachTurn(Ordinal);
    }
}

public abstract partial record EffectDef
{
    /// <summary>CR 701.50b, 701.50d. A single action for the permanent the ability named.</summary>
    internal sealed record ConniveSelf(int Amount) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) =>
            context.Source is { } self
                ? Fx.ConniveAsync(self, self.ObjectMeant(context.Resolution.SourceObject), Amount, context.Resolution)
                : ValueTask.CompletedTask;
    }

    /// <summary>CR 701.44c, 400.7. Every repetition names the same object.</summary>
    internal sealed record ExploreSelf(int Count) : EffectDef
    {
        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } self) return;
            var subject = self.ObjectMeant(context.Resolution.SourceObject);
            for (var i = 0; i < Count; i++)
                await ExploreAction.ExploreAsync(self, subject, context.Resolution).ConfigureAwait(false);
        }
    }
}
