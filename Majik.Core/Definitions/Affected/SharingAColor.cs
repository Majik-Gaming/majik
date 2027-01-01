using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"Target creature and each other creature that shares a color with it": one target, and the creatures
    /// that share a color with it as the effect resolves (CR 115.1, 615.11). The others are not targets. An illegal
    /// target takes them with it (CR 608.2b), and a colorless one shares no color with anything (CR 105.2c).</summary>
    public sealed record SharingAColor(int Slot) : Affected
    {
        internal override bool OnlyWhileACreature => true;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.SharingAColor({DefinitionLiterals.Number(Slot)})";

        internal override IEnumerable<Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) =>
            Game.Activating.ActivationTargetPreview.Single(activation, game, game.Self.Game?.Services.Effects)
                ?.LegalCandidates.OfType<Permanent>() ?? [];

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Target(Slot) is Permanent { IsPresentOnBattlefield: true } target
                ? [.. Group(target, context.Scope.Players)] : [];

        /// <summary>The target and every other creature that shares a color with it now.</summary>
        internal static IEnumerable<Permanent> Group(Permanent target, IEnumerable<Player> players)
        {
            var colors = CurrentCharacteristics.Colors(target);
            yield return target;
            foreach (var player in players)
                foreach (var card in player.Zones.Battlefield.CardsView)
                    if (card is Permanent { IsPresentOnBattlefield: true } other && other != target
                        && other.IsEffectivelyCreature() && CurrentCharacteristics.Colors(other).Overlaps(colors))
                        yield return other;
        }
    }
}
