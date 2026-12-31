using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The life a bot expects this mandatory instruction to take from <paramref name="player"/> in each of their
    /// upkeeps; 0 when it takes none.</summary>
    internal virtual int OwnUpkeepLoss(Player player) => 0;

    internal virtual string? RevealedLifeWords() => null;

    public enum TopManaValueWording { Its, TheCards, ThatCards }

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

        /// <summary>The instruction that uses the facts as revealed, after the attempted move (CR 608.2h, 614.6).</summary>
        public EffectDef? Then { get; init; }

        public TopManaValueWording ManaValueWording { get; init; }

        internal override BotIntent Intent => (Who is Drawers.You ? BotIntent.CardAdvantage : BotIntent.None)
            | (Then?.Intent ?? BotIntent.None);
        internal override IEnumerable<EffectDef> InnerEffects => Present(Then);
        internal override TriggerOffer EventAmountNeeds => Then?.EventAmountNeeds ?? TriggerOffer.None;
        internal override bool HasInstructionValue => Then is not null;
        internal override int OwnUpkeepLoss(Player player) =>
            Then is LoseLife { Who: LifeLosers.You } ? TopCardWorth.UpkeepManaValue(player, player) : 0;
        public override bool TakesLife() => Then?.TakesLife() == true;
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then?.CardsTakenFromLibrary(probe, player) ?? 0;
        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            TopCardWorth.ForPlacement(this, game.Self, game.Self, source);
        internal override int AttackInstructionValue(in Players.Agents.AttackInstructionWorth worth) =>
            worth.ForController(TopCardWorth.ForPlacement(this, worth.Actor, worth.Controller, source: null));
        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then is not { } then
            ? 0 : then.LifeChange(probe with { RevealedManaValue = TopCardWorth.ManaValue(probe.Controller, probe.Controller) }, player);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var what = What is CostSpellFilter.Any ? "new CostSpellFilter.Any()" : CardKindPhrase.SourceIn(What, writer);
            if (what is null) return null;
            var otherwise = Otherwise is { } zone ? $", ZoneType.{zone}" : "";
            var rest = new List<string>();
            if (MayPut) rest.Add("MayPut = true");
            if (MaximumManaValue is { } most) rest.Add($"MaximumManaValue = {DefinitionLiterals.Number(most)}");
            if (Then is { } after)
            {
                if (after.SourceIn(writer) is not { } then) return null;
                rest.Add($"Then = {then}");
                if (ManaValueWording != TopManaValueWording.Its)
                    rest.Add($"ManaValueWording = EffectDef.TopManaValueWording.{ManaValueWording}");
            }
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
            var facts = Then is not null && top is Card card ? RevealedTopCard.Of(card, player) : (RevealedTopCard?)null;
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
            if (to is { } zone && player.IsInGame && showing.Shows(top))
            {
                await PutAsync(rc, player, top, zone, you).ConfigureAwait(false);
                // An Aura with nothing to enchant, or a card that can't enter, is still on top.
                if (matches && MayPut && Otherwise is { } other && player.IsInGame && showing.Shows(top))
                    await PutAsync(rc, player, top, other, you).ConfigureAwait(false);
            }

            if (facts is { } revealed && Then is { } then && you.IsInGame)
                await then.Resolve(context.WithRevealedTopCards([revealed])).ConfigureAwait(false);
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
