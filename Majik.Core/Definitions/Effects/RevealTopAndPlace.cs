using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Reveal the top card of your library. If it's a land card, put it onto the battlefield. Otherwise, put that
    /// card into your hand" (CR 701.20a, 608.2c). <paramref name="Who"/> reveals; a card <paramref name="What"/> describes
    /// goes to <paramref name="Matched"/> and any other to <paramref name="Otherwise"/>, or stays on top when there is no
    /// other place. It is not a draw (CR 121.1), and an empty library has nothing to reveal.</summary>
    public sealed record RevealTopAndPlace(Drawers Who, CostSpellFilter What, ZoneType Matched, ZoneType? Otherwise = null)
        : EffectDef
    {
        /// <summary>"You may put that card onto the battlefield": the controller's choice as this resolves (CR 603.5,
        /// 608.2d). A card not put there goes the other way, also one that can't enter (CR 303.4g).</summary>
        public bool MayPut { get; init; }

        /// <summary>"With mana value 3 or less": X counts 0 in a library (CR 202.3e).</summary>
        public int? MaximumManaValue { get; init; }

        internal override BotIntent Intent => Who is Drawers.You ? BotIntent.CardAdvantage : BotIntent.None;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || CardKindPhrase.SourceIn(What, writer) is not { } what) return null;
            var otherwise = Otherwise is { } zone ? $", ZoneType.{zone}" : "";
            var rest = new List<string>();
            if (MayPut) rest.Add("MayPut = true");
            if (MaximumManaValue is { } most) rest.Add($"MaximumManaValue = {DefinitionLiterals.Number(most)}");
            var more = rest.Count == 0 ? "" : $" {{ {string.Join(", ", rest)} }}";
            return writer.Using("Majik.Core.Zones",
                $"new EffectDef.RevealTopAndPlace({who}, {what}, ZoneType.{Matched}{otherwise}){more}");
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var players = Who is Drawers.You ? [context.Controller] : Who.Resolve(context);
            foreach (var player in players) await RevealAsync(context, player).ConfigureAwait(false);
        }

        private async ValueTask RevealAsync(EffectContext context, Player player)
        {
            var library = player.Zones.Library.CardsView;
            if (player.HasLost || library.Count == 0) return;
            var top = library[0];
            var rc = context.Resolution;
            var name = context.SourceName is { Length: > 0 } source ? source : "Reveal";
            using var showing = RevealAndChoose.ShowLibraryCards(player, [top], name, reveals: true,
                eventBus: ResolvingGame.EventBus(rc, null));

            var matches = CardKindPhrase.Matches(What, top)
                && (MaximumManaValue is not { } most || SpellManaValue.With(top, x: 0) <= most);
            var you = context.Controller;
            // With no seat to ask, the card is put there.
            if (matches && MayPut && rc.DecisionsOf(you) is { } decisions && decisions.IsSeated(you))
                matches = await decisions.MayAsync(you, rc.Game, $"{name}: put {top.Name} onto the battlefield?",
                    BotIntent.CheatIntoPlay, name, rc.Ct).ConfigureAwait(false);

            // CR 400.7, 800.4a: only the object revealed, and nothing for a player who has left.
            var to = matches ? Matched : Otherwise;
            if (to is not { } zone || player.HasLost || !showing.Shows(top)) return;
            await PutAsync(rc, player, top, zone, you).ConfigureAwait(false);
            // An Aura with nothing to enchant, or a card that can't enter, is still on top: it was not put there.
            if (matches && MayPut && Otherwise is { } other && !player.HasLost && showing.Shows(top))
                await PutAsync(rc, player, top, other, you).ConfigureAwait(false);
        }

        private static async ValueTask PutAsync(ResolutionContext rc, Player player, ICard card, ZoneType zone, Player you)
        {
            if (ZoneServiceRegistry.Get(player) is { } zones)
                await zones.MoveCardAsync(card, ZoneType.Library, zone, rc,
                    // CR 110.2a: it enters under the player who put it there.
                    zone == ZoneType.Battlefield ? you : null).ConfigureAwait(false);
            else
                ZoneService.MoveNonbattlefieldCards([card], zone);
        }
    }
}
