using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.116 — one declaration trigger per instance of myriad.</summary>
public static class Myriad
{
    public const string Keyword = "Myriad";

    public static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored) =>
        new(source: source, controller: controller, condition: Triggers.OnAttackSelf(source),
            effects: [new Effect($"{source.Name}: Myriad", ctx => ResolveAsync(source, ctx))],
            activeZones: [ZoneType.Battlefield], targets: null, interveningIf: null, targetRequests: null,
            activeWhen: null, modeRequest: null, damageDivision: null, optionalPrompt: null, interveningIfFor: null,
            targetRequestsFor: null, restored: restored)
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };

    private static async ValueTask ResolveAsync(Permanent source, ResolutionContext ctx)
    {
        var controller = ctx.You(source);
        if (ctx.TriggeringAttack?.DefendingPlayer is not { } defender
            || CombatStatus.Of(controller) is not { } combat || combat.AttackingPlayerId != controller.Id)
            return;

        // CR 508.5, 702.116a. The declaration names the excluded player, even if the
        // original attack was on a planeswalker or battle and that permanent has since left.
        HashSet<Player>? accepted = null;
        foreach (var opponent in ApnapOrdering.Players(combat.Game.Players, controller))
        {
            if (controller.HasLost) return;
            if (opponent.Id == defender.Id || opponent.HasLost || !combat.Game.AreOpponents(controller.Id, opponent.Id)) continue;
            if (await ctx.Decisions.MayAsync(controller, ctx.Game, $"Create a myriad copy for {opponent.Name}?",
                BotIntent.Token, source.Name, ctx.Ct).ConfigureAwait(false))
                (accepted ??= []).Add(opponent);
        }

        if (accepted is not null)
            await EntersAttacking.CreateMyriadCopiesAsync(ctx, combat, source, controller, accepted).ConfigureAwait(false);
    }
}
