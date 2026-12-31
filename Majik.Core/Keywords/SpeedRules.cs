using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Targeting;

namespace Majik.Core.Keywords;

/// <summary>CR 702.178–702.179 — the static ability that starts speed and the player rule that advances it.</summary>
public static class SpeedRules
{
    public const string Start = "Start your engines!";
    internal const string MaxSpeed = "Max speed";
    internal const string MaxSpeedPrefix = MaxSpeed + " — ";
    private sealed class OpponentLosesLife : IRecordsTriggerFiring
    {
        internal int? PreviousTurn { get; set; }
        public Type EventType => typeof(LifeChangedEvent);
        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            e is LifeChangedEvent change && MatchesLifeLoss(change, ability);

        public void Queued(ITriggeredAbility firing)
        {
            PreviousTurn = firing.Controller.LastSpeedTriggerTurn;
            firing.Controller.LastSpeedTriggerTurn = firing.Controller.Game!.TurnNumber;
        }

        public void Withdrawn(ITriggeredAbility firing) => firing.Controller.LastSpeedTriggerTurn = PreviousTurn;
    }

    internal static bool HasStartAbility(Permanent card)
    {
        if (card.IsFaceDown) return false;
        // This state-based check runs for every permanent of a player without speed.
        // Skip the keyword pass unless the object has the marker or a copy can supply it.
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is KeywordAbility { Keyword: Start }) return card.HasEffectiveKeyword(Start);

        return card.ActiveEffects is { } effects
            && Effects.CopyGifts.Latest(effects, card)?.Copy?.ActiveValues?.Spec.Values.HasKeyword(Start) == true
            && card.HasEffectiveKeyword(Start);
    }

    /// <summary>CR 702.178a, 702.179e: "Max speed" as a condition on abilities.</summary>
    internal static Effects.AbilityCondition Condition { get; } = new(
        HasMaxSpeed, Effects.GrantMutation.All, MaxSpeed, MaxSpeed, MaxSpeedPrefix, Effects.Layer.Abilities,
        static frame => new Definitions.MaxSpeedDef(frame))
    {
        ConditionFilter = ObjectFilter.YouHaveMaxSpeed,
    };

    internal static Effects.ConditionalSelfGrant Grant(IAbility ability, string? printed = null) =>
        Condition.Grant(ability, printed);

    internal static string? GrantedText(string? printed) => Condition.GrantedText(printed);

    internal static bool IsMaxSpeedGrant(Effects.ConditionalSelfGrant grant) =>
        KeywordAbility.NameOf(grant) == MaxSpeed;

    private static bool HasMaxSpeed(ICard card) =>
        (card.Zone is Zones.ZoneType.Battlefield or Zones.ZoneType.Stack ? card.Controller : card.Owner)
        is { HasMaxSpeed: true };

    /// <summary>CR 702.179c–f. Change speed, with no speed reading as zero.</summary>
    public static void Change(Player player, int amount)
    {
        var before = player.Speed;
        var speed = (int)Math.Clamp((long)before + amount, before == 0 ? 0 : 1, 4);
        if (speed == before) return;
        player.Speed = speed;
        if (player.Game is not { } game) return;
        if (before == 4 || speed == 4) game.Services.Effects.BumpGeneration();
        else game.Services.Effects.Invalidate();
        if (before == 0) RegisterTrigger(player, game.Services);
    }

    internal static void RegisterTrigger(Player player, GameServices services)
    {
        // A rules source represents this source-less trigger. No card can lose it.
        var trigger = Build(player);
        // #5823 — a copy of the game makes its own, so this one is not carried into it.
        services.Wiring.Add(trigger);
        services.Triggers.RegisterTriggeredAbility(trigger);
    }

    internal static TriggeredAbility Build(Player player, TriggerIdentity? restored = null) =>
        new(restored, Start, player, new OpponentLosesLife(), [new IncreaseSpeed()],
            interveningIfFor: static ability => ability.Controller.Speed is > 0 and < 4)
        {
            Program = TriggerProgram.OfRule(RuleTrigger.IncreaseSpeed),
        };

    internal static void CopyUndo(TriggeredAbility original, TriggeredAbility restored)
    {
        if (original.Condition is OpponentLosesLife before && restored.Condition is OpponentLosesLife after)
            after.PreviousTurn = before.PreviousTurn;
    }

    private sealed class IncreaseSpeed : IEffect
    {
        public string Description => "Increase your speed by 1";

        public ValueTask ExecuteAsync(ResolutionContext resolution)
        {
            Change(resolution.Controller, 1);
            return ValueTask.CompletedTask;
        }
    }

    private static bool MatchesLifeLoss(LifeChangedEvent change, ITriggeredAbility ability)
    {
        var player = ability.Controller;
        return change.NewLife < change.PreviousLife && CanAdvanceThisTurn(player)
            && ContextOpponents.Of(player.Game!.Players, player).Contains(change.Player);
    }

    internal static bool CanAdvanceThisTurn(Player player) =>
        player is { Speed: > 0 and < 4, HasLost: false, Game: { } game }
        && game.Services.Effects.ActivePlayer == player && player.LastSpeedTriggerTurn != game.TurnNumber;
}
