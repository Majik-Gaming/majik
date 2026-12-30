using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.Keywords;

/// <summary>"Creatures you control get +P/+T until end of turn": the creatures
/// the controller controls as it resolves (CR 611.2c).</summary>
public sealed class CreaturesYouControlGetUntilEndOfTurnEffect(int power, int toughness) : IEffect
{
    public string Description => $"creatures you control get +{power}/+{toughness} until end of turn";

    public ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        if ((Players.Player?)ctx.Controller is not { } you) return ValueTask.CompletedTask;
        using (Majik.Core.Primitives.Fx.ChangeTogether(ctx))
        {
            foreach (var creature in you.Zones.Battlefield.GetCards().Creatures().ToList())
            {
                (you.Game?.Services.Effects ?? creature.ActiveEffects)?.Register(PtEffects.PumpUntilEndOfTurn(creature, power, toughness));
            }
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>"This creature deals N damage to each opponent": the ability's
/// source deals it (CR 120.3), to each opponent of its controller still in the
/// game (CR 102.2).</summary>
public sealed class SourceDealsDamageToEachOpponentEffect(int amount) : IEffect
{
    public string Description => $"this creature deals {amount} damage to each opponent";

    public ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        if ((Players.Player?)ctx.Controller is not { } you || ((ICard?)ctx.Source ?? ctx.SourceCard) is not { } source) return ValueTask.CompletedTask;
        // In APNAP order (CR 101.4).
        using (Majik.Core.Primitives.Fx.ChangeTogether(ctx))
        {
            foreach (var opponent in Primitives.EachPlayer.OpponentsOf(ctx, you)) Primitives.Fx.DealDamageFrom(source, opponent, amount);
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>"You gain N life" (CR 119.3).</summary>
public sealed class YouGainLifeEffect(int amount) : IEffect
{
    public string Description => $"you gain {amount} life";

    public ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        if ((Players.Player?)ctx.Controller is { } you) Primitives.Fx.GainLife(you, amount);
        return ValueTask.CompletedTask;
    }
}

/// <summary>"Tap target [permanent]" (CR 701.26a): the ability's one target,
/// if it is still a permanent on the battlefield.</summary>
public sealed class TapTheTargetEffect : IEffect
{
    public string Description => "tap target creature an opponent controls";

    public ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        if (ctx.ChosenTargets is [[Permanent { IsPresentOnBattlefield: true } target, ..], ..])
            Primitives.Fx.Tap(target, (Players.Player?)ctx.Controller);
        return ValueTask.CompletedTask;
    }
}

/// <summary>"[You may] discard a card. If you do, draw a card." (CR 701.9a):
/// the controller chooses the card; with no card in hand nothing is discarded
/// and no card is drawn. The "you may" is the ability's own prompt (CR 603.5).</summary>
public sealed class DiscardACardThenDrawEffect : IEffect
{
    public string Description => "discard a card. If you do, draw a card";

    public async ValueTask ExecuteAsync(ResolutionContext ctx)
    {
        if ((Players.Player?)ctx.Controller is not { } you) return;
        var hand = you.Zones.Hand.GetCards().ToList();
        if (hand.Count == 0) return;
        var card = hand.Count == 1 || ctx.DecisionsOf(you) is not { } decisions
            ? hand[0]
            : (await decisions.Ask(new Decisions.ChooseOne<Cards.ICard>(
                you,
                new Decisions.DecisionContext(Decisions.DecisionReason.FromHand) { Intent = BotIntent.Discard },
                hand), ctx.Ct).ConfigureAwait(false))!;
        Primitives.Fx.DiscardCard(you, card, wasCost: false, you.Game?.Services.EventBus);
        await Primitives.Fx.DrawCardsAsync(you, 1, ctx).ConfigureAwait(false);
    }
}

/// <summary>
/// The effects the text route reads after "Whenever you exert a creature,"
/// (CR 603.2, 701.43). The whole sentence must be the effect; anything else
/// is read by nobody here, and the card's line is then not built from its text.
/// </summary>
public static partial class ExertLinkedEffects
{
    [GeneratedRegex(@"^creatures you control get \+(?<p>\d+)/\+(?<t>\d+) until end of turn$", RegexOptions.CultureInvariant)]
    private static partial Regex TeamGets();

    [GeneratedRegex(@"^this creature deals (?<n>\d+) damage to each opponent and you gain (?<life>\d+) life$", RegexOptions.CultureInvariant)]
    private static partial Regex DrainsEachOpponent();

    private const string TapTheirs = "tap target creature an opponent controls";

    /// <summary>The targets <paramref name="effectText"/> names: "target
    /// creature an opponent controls" (CR 115.1), an opponent of the player
    /// choosing.</summary>
    public static IReadOnlyList<Players.Agents.TargetRequest>? TargetsOf(string effectText) =>
        effectText.Trim() != TapTheirs ? null :
        [
            Majik.Core.Players.Agents.TargetRequest.For(
                new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)
                    & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None) { Description = TapTheirs },
                BotIntent.Removal),
        ];

    /// <summary>The effects of "Whenever you exert a creature, <paramref name="effectText"/>.", or null.</summary>
    public static IReadOnlyList<IEffect>? Read(string effectText)
    {
        var text = effectText.Trim();
        if (text == TapTheirs) return [new TapTheTargetEffect()];
        if (text == "you may discard a card. If you do, draw a card") return [new DiscardACardThenDrawEffect()];
        var drain = DrainsEachOpponent().Match(text);
        if (drain.Success)
        {
            return
            [
                new SourceDealsDamageToEachOpponentEffect(int.Parse(drain.Groups["n"].Value, CultureInfo.InvariantCulture)),
                new YouGainLifeEffect(int.Parse(drain.Groups["life"].Value, CultureInfo.InvariantCulture)),
            ];
        }
        var team = TeamGets().Match(text);
        if (team.Success)
        {
            return
            [
                new CreaturesYouControlGetUntilEndOfTurnEffect(
                    int.Parse(team.Groups["p"].Value, CultureInfo.InvariantCulture),
                    int.Parse(team.Groups["t"].Value, CultureInfo.InvariantCulture)),
            ];
        }
        return null;
    }
}
