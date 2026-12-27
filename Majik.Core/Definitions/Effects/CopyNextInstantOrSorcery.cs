using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 603.7b, 603.7d–e, 514.2. Copy your next instant or sorcery cast this turn.</summary>
    internal sealed record CopyNextInstantOrSorcery(bool UsesIt = false, bool Joined = false) : EffectDef
    {
        internal static readonly CostSpellFilter CastFilter = new CostSpellFilter.Either(
            new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery),
            UsesAnd: false);

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff;

        internal override string SourceIn(DefinitionSourceWriter writer) => (UsesIt, Joined) switch
        {
            (true, true) => "new EffectDef.CopyNextInstantOrSorcery(UsesIt: true, Joined: true)",
            (true, false) => "new EffectDef.CopyNextInstantOrSorcery(UsesIt: true)",
            (false, true) => "new EffectDef.CopyNextInstantOrSorcery(Joined: true)",
            _ => "new EffectDef.CopyNextInstantOrSorcery()",
        };

        internal override ValueTask Resolve(EffectContext context) => Register(context.Resolution);

        internal static ValueTask Register(ResolutionContext resolution)
        {
            if ((resolution.SourceCard ?? resolution.Source) is { } card && ResolvingGame.Triggers(resolution, null) is { } triggers)
            {
                var operands = DelayedObjectOperands.Capture(resolution, card, About.NoObject)
                    with { ExpiresAtCleanup = true };
                triggers.RegisterDelayed(new TriggerProgram.NextInstantOrSorceryCopyProgram()
                    .Build(operands, resolution.Controller, identity: null));
            }
            return ValueTask.CompletedTask;
        }
    }
}
