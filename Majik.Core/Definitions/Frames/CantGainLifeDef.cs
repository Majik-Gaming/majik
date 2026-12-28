using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.CardData;

namespace Majik.Core.Definitions;

/// <summary>A standing prohibition on gaining life (CR 119.7 and 614.17).</summary>
public sealed record CantGainLifeDef(TriggerPlayer Whose = TriggerPlayer.APlayer, bool EnchantedPlayer = false) : FrameDef
{
    internal const string All = "Players can't gain life.";
    internal const string Opponents = "Your opponents can't gain life.";
    internal const string Enchanted = "Enchanted player can't gain life.";

    internal string? PrintedText() => (Whose, EnchantedPlayer) switch
    {
        (TriggerPlayer.APlayer, true) => Enchanted,
        (TriggerPlayer.APlayer, false) => All,
        (TriggerPlayer.AnOpponent, false) => Opponents,
        _ => null,
    };

    internal override string SourceIn(DefinitionSourceWriter writer) =>
        EnchantedPlayer ? "new CantGainLifeDef(EnchantedPlayer: true)" : $"new CantGainLifeDef(TriggerPlayer.{Whose})";

    internal override void Materialize(FrameBuildContext context)
    {
        var source = (Permanent)context.Card;
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new CantGainLife(player =>
            source.IsPresentOnBattlefield && source.HasAttachedAbility(ability)
            && source.Controller is { HasLost: false } controller
            && (EnchantedPlayer ? ReferenceEquals(player, source.Enchanted) : Whose switch
            {
                TriggerPlayer.APlayer => true,
                TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(controller, player),
                TriggerPlayer.You => ReferenceEquals(controller, player),
                _ => false,
            }), source: source));
    }
}
