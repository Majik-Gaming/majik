using Majik.Core.Primitives;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.CardData.SpellTemplates.Templates.Bespoke;

/// <summary>
/// Deflecting Palm / Honorable Passage / Intervention Pact / Reverse Damage
/// family — "The next time a source of your choice would deal damage to
/// {you|any target} this turn, prevent that damage." Optional rider:
///
///   - Deflecting Palm:   "If damage is prevented this way, ~ deals that
///                         much damage to that source's controller."
///   - Honorable Passage: "If damage from a red source is prevented this
///                         way, ~ deals that much damage to the source's
///                         controller."
///   - Intervention Pact: "You gain life equal to the damage prevented this way."
///   - Reverse Damage:    "You gain life equal to the damage prevented this way."
///
/// v1 stub:
///   - Beneficiary is always <see cref="SpellBindContext.Caster"/>. The
///     "you" texts match exactly. Honorable Passage's "any target" variant
///     binds but is lossy — the shield still only fires for damage aimed
///     at the caster (real "choose a target" plumbing would require an
///     extra target request + per-target shield).
///   - The source is chosen as the effect resolves (CR 609.7a) and only that object's damage is
///     prevented. See <see cref="PreventNextDamageFromChosenSourceShield"/>.
///   - Rider semantics:
///       * Deflecting Palm: <c>source's controller</c>.LoseLife(prevented).
///       * Intervention Pact / Reverse Damage: caster.GainLife(prevented).
///       * Honorable Passage's red-source-only rider is dropped (lossy) —
///         the shield still prevents, but the bounce-damage clause is
///         skipped because we can't ask the damage source for its color.
///
/// Requires <see cref="SpellBindContext.Replacements"/> — same gating
/// pattern as <see cref="Templates.Misc.FogTemplate"/>.
///
/// CR 615 (damage prevention), CR 614 (replacement effects).
/// </summary>
public sealed class DeflectingPalmFamilyTemplate : ISpellTemplate
{
    // Matches the lead clause for all four cards, capturing the "you" vs.
    // "any target" beneficiary and the optional rider text after the
    // "prevent that damage." sentence.
    //
    // Tolerates a small amount of whitespace / punctuation variation that
    // OracleTextNormalizer doesn't fully strip. The rider is captured
    // greedy-to-end-of-text so each Rehydrate can classify it.
    private static readonly Regex Pattern = new(
        @"^the\s+next\s+time\s+a\s+source\s+of\s+your\s+choice\s+would\s+deal\s+damage\s+to\s+(?<who>you|any\s+target)\s+this\s+turn,\s+prevent\s+that\s+damage\.?(?<rider>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex BounceToControllerRider = new(
        @"if\s+damage\s+is\s+prevented\s+this\s+way,\s+[^.]*?\s+deals?\s+that\s+much\s+damage\s+to\s+(?:that|the)\s+source'?s\s+controller",
        RegexOptions.IgnoreCase);

    private static readonly Regex RedBounceToControllerRider = new(
        @"if\s+damage\s+from\s+a\s+red\s+source\s+is\s+prevented\s+this\s+way,\s+[^.]*?\s+deals?\s+that\s+much\s+damage\s+to\s+(?:that|the)\s+source'?s\s+controller",
        RegexOptions.IgnoreCase);

    private static readonly Regex GainLifeRider = new(
        @"you\s+gain\s+life\s+equal\s+to\s+the\s+damage\s+prevented\s+this\s+way",
        RegexOptions.IgnoreCase);

    // Rider kinds — persisted as a single string in the param dict so the
    // compiled fast path round-trips them cleanly.
    private const string RiderNone = "none";
    private const string RiderBounce = "bounce";       // Deflecting Palm
    private const string RiderRedBounce = "red_bounce"; // Honorable Passage (lossy)
    private const string RiderGainLife = "gain_life";   // Intervention Pact, Reverse Damage

    public int Priority => 90;
    public string Name => "DeflectingPalmFamily";
    public BotIntent Intent => BotIntent.Protection;

    public bool CanBind(SpellBindContext ctx) => ctx.Replacements is not null;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText)
    {
        var m = Pattern.Match(oracleText);
        if (!m.Success) return null;

        var rider = m.Groups["rider"].Value ?? string.Empty;
        string riderKind;
        if (RedBounceToControllerRider.IsMatch(rider)) riderKind = RiderRedBounce;
        else if (BounceToControllerRider.IsMatch(rider)) riderKind = RiderBounce;
        else if (GainLifeRider.IsMatch(rider)) riderKind = RiderGainLife;
        else riderKind = RiderNone;

        return new Dictionary<string, string>
        {
            ["who"] = m.Groups["who"].Value.Equals("you", StringComparison.OrdinalIgnoreCase) ? "you" : "any",
            ["rider"] = riderKind,
        };
    }

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx)
    {
        var bus = ctx.Replacements!;
        var caster = ctx.Caster;
        var riderKind = @params.TryGetValue("rider", out var r) ? r : RiderNone;

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: Array.Empty<TargetRequest>(),
            EffectFactory: _ => new IEffect[]
            {
                new Effect("deflecting-palm-family", rc => RegisterShieldAsync(
                    rc, ResolvingGame.Replacements(rc, bus), riderKind, rc.YouOf(caster), ctx.Card)),
            });
    }

    /// <summary>CR 609.7a - "a source of your choice" is chosen as the effect resolves: a permanent, a spell, or
    /// the source of an ability on the stack. With no game (an effect run by hand) the shield takes any source.</summary>
    internal static async ValueTask RegisterShieldAsync(
        ResolutionContext rc, ReplacementBus live, string riderKind, Player you, ICard? spellSource)
    {
        DamageSourceChoice? source = null;
        if (rc.Game is { } game)
        {
            var onStack = (ResolvingGame.Stack(rc, null)?.GetAll() ?? []).Select(entry => (Entry: (object)entry, Card: entry switch
            {
                Majik.Core.Spells.ISpell spell => spell.Card,
                IActivatedAbility activated => activated.Source as ICard,
                ITriggeredAbility triggered => triggered.Source as ICard,
                _ => null,
            })).Where(e => e.Card is not null).ToList();
            // The likeliest threat first: what an opponent has on the stack, then their creatures.
            var command = game.AllPlayers.Where(player => !player.HasLost)
                .SelectMany(player => player.Zones.Command.CardsView)
                .Where(card => card is not Card { ShowsFaceDown: true });
            var candidates = onStack.Select(e => e.Card!).Concat(EveryBattlefield.Permanents(you, chosen: null)).Concat(command)
                .Where(c => !ReferenceEquals(c, spellSource))
                .Distinct()
                .OrderBy(c => ReferenceEquals(c.Controller, you) ? 2 : c.IsPresentOnBattlefield ? 1 : 0)
                .ThenBy(c => c.Zone == Majik.Core.Zones.ZoneType.Stack ? 0 : CurrentCharacteristics.IsCreature(c) ? 1 : 2)
                .ToList();
            if (candidates.Count == 0) return;
            var chosen = rc.Decisions.IsSeated(you)
                ? await rc.Decisions.FromPileAsync(you, candidates, "source of your choice", BotIntent.Protection, rc.Ct)
                    .ConfigureAwait(false)
                : candidates[0];
            if (chosen is Card card) source = DamageSourceChoice.Of(card, onStack.FirstOrDefault(e => ReferenceEquals(e.Card, card)).Entry);
        }
        live.Register(BuildShield(riderKind, you, spellSource, source));
    }

    // The live shield and the payment preview read the same immediate consequence (CR 615.5).
    internal static PreventNextDamageFromChosenSourceShield BuildShield(
        string riderKind, Player caster, ICard? spellSource, DamageSourceChoice? chosen = null) =>
        new(caster, source: spellSource)
        {
            Chosen = chosen,
            Aftermath = riderKind switch
            {
                RiderBounce => new PreventionAftermath.ReturnDamage((object?)spellSource ?? caster),
                RiderGainLife => new PreventionAftermath.GainLife(),
                _ => null,
            },
        };
}
