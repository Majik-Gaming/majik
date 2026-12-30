using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;

namespace Majik.Core.Effects;

/// <summary>
/// "Create N [predefined] tokens" (CR 701.7, 111.10): the controller of the
/// resolving spell or ability creates them through the one builder,
/// <see cref="TokenFactory.CreatePredefined"/>, as one creation a doubler can
/// replace (CR 614.1a). With <paramref name="investigate"/> each is its own
/// investigate (CR 701.16a). With <paramref name="plusOneCounters"/> each
/// enters with that many +1/+1 counters: "incubate N" (CR 701.53a). A Role
/// is created attached to a creature, by <see cref="Definitions.EffectDef.CreateRole"/>.
/// </summary>
public sealed class CreatePredefinedTokenEffect(
    PredefinedToken token, int count, bool tapped = false, bool investigate = false, int plusOneCounters = 0)
    : IEffect
{
    // An ordinary batch uses the affected player's replacement choices (CR 614.16, 616.1).
    internal static ValueTask CreateBatchAsync(PredefinedToken token, int amount, bool entersTapped,
        ResolutionContext context, Player creator) =>
        TokenFactory.CreatePredefinedAsync(token, creator, amount, context, entersTapped);

    internal static ValueTask CreateBatchAsync(PredefinedToken token, int amount, bool entersTapped,
        ResolutionContext context, IEnumerable<Player> creators) =>
        TokenFactory.CreatePredefinedAsync(token, creators, amount, context, entersTapped);

    public string Description { get; } = investigate
        ? $"investigate{(count == 1 ? "" : $" {count} times")}"
        : token == PredefinedToken.Incubator && count == 1 && !tapped
            ? $"incubate {plusOneCounters}"
            : $"create {count} {(tapped ? "tapped " : "")}{token.Name} token{(count == 1 ? "" : "s")}";

    public async ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        // CR 608.2 — "you" is the controller of the resolving object.
        var you = ctx.Controller;
        var zones = ResolvingGame.Zones(ctx, ZoneServiceRegistry.Get(you));
        if (investigate)
        {
            for (var i = 0; i < count; i++)
                await Fx.InvestigateAsync(you, ctx, zones).ConfigureAwait(false);
            return;
        }

        await TokenFactory.CreatePredefinedAsync(token, you, count, ctx, tapped, zones, plusOneCounters)
            .ConfigureAwait(false);
    }
}
