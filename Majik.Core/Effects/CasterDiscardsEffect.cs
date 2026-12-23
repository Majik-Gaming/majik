using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// #3936 — "Discard N cards", said of the spell's controller. The player
/// discarding chooses them all, then they are discarded together
/// (<see cref="DiscardChoice"/>, CR 701.9a); with fewer cards in hand they
/// discard them all (CR 609.3).
/// </summary>
public sealed class CasterDiscardsEffect(int count, Player caster) : IEffect
{
    public string Description => $"discard {count}";

    public async ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        var player = ResolvingGame.PlayerFor(ctx, caster);
        await DiscardChoice.DiscardAsync(ctx, player, count).ConfigureAwait(false);
    }

    /// <summary>The spell that only does this.</summary>
    public static SpellDefinition Spell(int count, Player caster)
    {
        IReadOnlyList<IEffect> effects = new IEffect[] { new CasterDiscardsEffect(count, caster) };
        return new SpellDefinition(
            Modes: Array.Empty<string>(), HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => effects);
    }
}
