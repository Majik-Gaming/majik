using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    /// <summary>Extra firings a cast adds beside the current public board, for an ordinary land drop on a future turn.</summary>
    public static int ExtraLandfallFirings(GameContext game, ICard card)
    {
        var you = game.Self;
        if (card is not Permanent { IsFaceDown: false } permanent || card.IsVanillaShell || LegendRulePolicy.WouldBeASecond(card, you))
            return 0;

        var landfalls = RepeatableLandfall(permanent);
        var modifiers = 0;
        foreach (var registration in permanent.BattlefieldRegistrationsMade)
        {
            if (registration.IsOnFace(permanent.UpFaceOrdinal)
                && registration.PrintedFrame is RuleEffects.TriggerCountFrame
                {
                    Cause: TriggerCountCause.BattlefieldMove { MatchesOrdinaryLand: true },
                    Change: TriggerCountChange.AddOne
                })
                modifiers++;
        }

        var existing = landfalls == 0 ? 0 : you.Game?.Services.Effects.AdditionalLandfallRules(you) ?? 0;
        var extra = landfalls * existing;
        if (modifiers == 0) return extra;

        // Credit only the additional firings. The permanent and each unmodified ability have their own valuation.
        var boardLandfalls = 0;
        foreach (var other in you.Zones.Battlefield.CardsView)
            if (other is Permanent watcher && !ReferenceEquals(watcher, permanent))
                boardLandfalls += RepeatableLandfall(watcher);
        return extra + modifiers * (boardLandfalls + landfalls);
    }

    private static int RepeatableLandfall(Permanent permanent)
    {
        var count = 0;
        var abilities = permanent.Zone == ZoneType.Battlefield ? permanent.EffectiveAbilities : permanent.Abilities;
        foreach (var ability in abilities)
            if (ability is TriggeredAbility
                {
                    OnceEachTurnLine: null,
                    Definition: { When: TriggerDef.ObjectEnters { IsLandfall: true }, If: null }
                } trigger && trigger.ActiveZones.Contains(ZoneType.Battlefield))
                count++;
        return count;
    }
}
