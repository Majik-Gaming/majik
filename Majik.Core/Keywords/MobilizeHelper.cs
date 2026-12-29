using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.181 — Mobilize N. "Whenever this creature attacks, create N tapped
/// and attacking 1/1 red Warrior creature tokens. Sacrifice them at the
/// beginning of the next end step."
///
/// <para>Shared by every Mobilize card: a factory attaches the attack trigger
/// with <see cref="AttachTo"/>, and the card-text keyword binder does the same
/// for a card with no factory. The tokens join combat through
/// <see cref="EntersAttacking"/> (CR 508.4), so they do not trigger "whenever a
/// creature attacks".</para>
/// </summary>
public static class MobilizeHelper
{
    public const int TokenPower = 1;
    public const int TokenToughness = 1;

    /// <summary>The 1/1 red Warrior token spec minted by Mobilize.</summary>
    public static TokenFactory.TokenSpec WarriorTokenSpec { get; } =
        new(
            Power: TokenPower,
            Toughness: TokenToughness,
            Subtypes: new[] { CardSubtype.Warrior },
            Keywords: null,
            Colors: new[] { ManaColor.Red });

    /// <summary>
    /// Build (and optionally register) the Mobilize <paramref name="count"/>
    /// attack-triggered ability on <paramref name="source"/>.
    /// </summary>
    public static TriggeredAbility AttachTo(Permanent source, int count, TriggerManager? triggers = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Mobilize N ≥ 0.");

        var owner = source.Owner;

        var effect = new Effect(
            $"{source.Name}: Mobilize {count} — create {count} tapped & attacking 1/1 red Warriors",
            ctx => ResolveAsync(ctx, source, count, ResolvingGame.Triggers(ctx, triggers)));

        var trigger = new TriggeredAbility(
            source: source,
            controller: owner ?? source.Controller!,
            condition: Triggers.OnAttackSelf(source),
            effects: new IEffect[] { effect },
            activeZones: new[] { ZoneType.Battlefield }) { KeywordName = "Mobilize" };

        source.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);
        return trigger;
    }

    private static async ValueTask ResolveAsync(
        ResolutionContext ctx, Permanent source, int count, TriggerManager? triggers)
    {
        // CR 109.5, 603.3a: the controller of the resolving trigger; the delayed
        // sacrifice it makes takes the same player (CR 603.7e).
        var controller = ctx.You(source);
        var tokens = await EntersAttacking.CreateTokenEntrantsAsync(ctx, controller, WarriorTokenSpec, count)
            .ConfigureAwait(false);
        if (triggers is not null && tokens.Count != 0)
            NextEndStep.Sacrifice(ctx, source, controller, TokenFactory.AboutEntrants(tokens), triggers);
    }

    /// <summary>
    /// CR 603.7 — delayed one-shot: sacrifice <paramref name="tokens"/> at the
    /// beginning of the next end step.
    /// </summary>
    public static void SacrificeAtNextEndStep(
        ICard source,
        Player controller,
        IReadOnlyList<Permanent> tokens,
        TriggerManager triggers) =>
        SacrificeAtNextEndStep(source, controller, tokens, triggers, ResolutionContext.For(controller, null, null, null));

    internal static void SacrificeAtNextEndStep(ICard source, Player controller, IReadOnlyList<TokenFactory.TokenEntrant> tokens,
        TriggerManager triggers, ResolutionContext context)
    {
        if (tokens.Count > 0)
            NextEndStep.Sacrifice(context, source, controller, TokenFactory.AboutEntrants(tokens), triggers);
    }

    internal static void SacrificeAtNextEndStep(ICard source, Player controller, IReadOnlyList<Permanent> tokens,
        TriggerManager triggers, ResolutionContext context)
    {
        if (tokens.Count == 0) return;
        NextEndStep.Sacrifice(context, source, controller, About.Objects(tokens), triggers);
    }

    /// <summary>
    /// CR 603.7 — delayed one-shot: exile <paramref name="tokens"/> at the
    /// beginning of the next end step, whoever controls them then.
    /// </summary>
    public static void ExileAtNextEndStep(
        ICard source,
        Player controller,
        IReadOnlyList<Permanent> tokens,
        TriggerManager triggers)
    {
        ArgumentNullException.ThrowIfNull(triggers);
        if (tokens.Count == 0) return;
        var fate = new TokenFate(TokenFateAction.Exile, TokenFateTiming.NextEndStep,
            tokens.Count == 1 ? TokenFateReference.It : TokenFateReference.Them);
        fate.Schedule(ResolutionContext.For(controller, null, null, null), source, About.Objects(tokens), triggers);
    }
}
