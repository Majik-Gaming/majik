using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// The named players each sacrifice <paramref name="Count"/> permanents of their choice (one without it) that
    /// <paramref name="What"/> matches as it is now, and with <paramref name="Also"/> one more of that other kind.
    /// They choose in turn order from the active player, each knowing the earlier choices and making all of their own
    /// before the next, then everything chosen is sacrificed at once (CR 101.4, 110.2, 701.21a). A player with fewer
    /// gives what they have (CR 609.3). "Each", "that player" and "its controller" target nobody (CR 115.1). "That
    /// spell or ability's controller" is whoever aimed, also after it has left the stack (CR 608.2h).
    /// </summary>
    /// <param name="AfterChoice">The card prints "with [keyword]" after "of their choice" and not before it.</param>
    public sealed record PlayerSacrifices(Drawers Who, ObjectFilter What, QuantityDef? Count = null, ObjectFilter? Also = null,
        bool AfterChoice = false) : EffectDef
    {
        // The filter names no source and no "you", so it reads the same for every player asked.
        public ObjectFilter What { get; } = Readable(What);
        public ObjectFilter? Also { get; } = Also is null ? null : Readable(Also);
        // One written way for "a": no count.
        public QuantityDef? Count { get; } = Count is QuantityDef.Fixed { Value: 1 } ? null : Count;

        private static ObjectFilter Readable(ObjectFilter kind) => LiveDefinition.Supports(kind) && LiveDefinition.NeedsNoSource(kind)
            ? kind : throw new ArgumentException("The filter must describe the permanent alone.", nameof(kind));

        internal override bool HasChapterGame => true;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || writer.Filter(What) is not { } what) return null;
            var text = $"new EffectDef.PlayerSacrifices({who}, {what}";
            if (Count is { } count)
            {
                if (count.SourceIn(writer) is not { } many) return null;
                text += $", Count: {many}";
            }
            if (Also is { } second)
            {
                if (writer.Filter(second) is not { } other) return null;
                text += $", Also: {other}";
            }
            return text + (AfterChoice ? ", AfterChoice: true)" : ")");
        }

        internal override int? TargetPlayerSlot => Who is Drawers.Target target ? target.Slot : null;

        internal override EffectDef? AboutTargetPlayer(int slot) =>
            Who is Drawers.Target ? this with { Who = new Drawers.Target(slot) } : null;

        internal override EffectDef? AtJoinedTarget(int slot) => AboutTargetPlayer(slot);

        internal override TriggerOffer EventAmountNeeds => Count?.EventAmountOffer ?? TriggerOffer.None;

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        // The seat aimed at is the one that gives something up.
        internal override BotIntent Intent => Who is Drawers.Target ? BotIntent.Removal : BotIntent.None;

        // After "becomes the target" the player who sacrifices is whoever aimed: a card of theirs, and no life.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, 0, -1, 0);

        internal bool Matches(Permanent permanent) => Matches(What, permanent);

        internal bool MatchesAlso(Permanent permanent) => Also is not null && Matches(Also, permanent);

        internal (Func<Permanent, bool> Kind, string Description)[] Kinds(int count) =>
            [.. Enumerable.Repeat<(Func<Permanent, bool>, string)>((Matches, Question(What, 1)), count),
                (MatchesAlso, Question(Also!, 1))];

        private static bool Matches(ObjectFilter kind, Permanent permanent) =>
            LiveDefinition.Matches(kind, new LiveScope(null, null, permanent.ActiveEffects), permanent);

        // Whether a spell cast now, that names no target, has anybody to take anything from (#4318).
        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => Who switch
        {
            Drawers.Each { Group: DamagedPlayers.Opponents } => probe => Takes(probe, ApnapOrdering.Opponents(probe.Ctx, probe.Caster)),
            Drawers.Each => probe => Takes(probe, ApnapOrdering.Players(probe.Ctx)),
            Drawers.EachOtherPlayer => probe => Takes(probe,
                ApnapOrdering.Players(probe.Ctx).Where(player => !ReferenceEquals(player, probe.Caster))),
            _ => null,
        };

        private bool Takes(SpellEmptinessProbe probe, IEnumerable<Player> players) =>
            players.Any(player => SacrificeChoice.Controlled(player).Any(permanent =>
                (Matches(permanent) || MatchesAlso(permanent))
                && SacrificeChoice.CanSacrifice(player, permanent, new(probe.Spell, IsCost: false))));

        internal override bool HasInstructionValue => Who is Drawers.Each or Drawers.EachOtherPlayer or Drawers.Target;

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            SacrificeWorth.Of(this, game.Self, SacrificeWorth.Named(this, game, game.Self));

        internal override int? InstructionTargetValue(GameContext game, object candidate) =>
            Who is Drawers.Target && candidate is Player player ? SacrificeWorth.Of(this, game.Self, [player]) : null;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            worth.Recipient(Who) is not { } recipient ? 0
                : ContextOpponents.AreOpposed(worth.Actor, recipient) ? SacrificeWorth.Loss(this, recipient)
                : -SacrificeWorth.Loss(this, recipient);

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            Who is Drawers.You && What is ObjectFilter.HasCardType { Type: CardType.Land }
                ? -worth.ForController(worth.Controller.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(land => CurrentCharacteristics.HasType(land, CardType.Land))
                    .Select(SacrificeTradePolicy.CostOfGivingUp).DefaultIfEmpty(0).Min()) : 0;

        internal override void ProjectSequenceWorth(ref SequenceWorth worth) => worth.Add(this);

        internal override double ModeWorth(ModeJudge.View view) => view.Sacrifices(this);

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Who is Drawers.Target && targets is [var target] && Count is null && SacrificeNounWords.Print(What, plural: false) is { } noun
                ? $"have {target.Description} sacrifice {SliceInfo.Article(noun)} {noun}" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var count = Count?.Evaluate(context) ?? 1;
            var players = Who.Resolve(context);
            if (count <= 0 || players.Count == 0) return default;
            return count == 1 && Also is null
                ? SacrificeOfTheirChoice(context, players, What, Matches)
                : SacrificeSeveral(context, players, count);
        }

        private static string Question(ObjectFilter what, int count) =>
            count == 1
                ? SacrificeNounWords.Print(what, plural: false) is { } one ? $"Choose {SliceInfo.Article(one)} {one} to sacrifice"
                    : $"Choose {PermanentNounFamily.Print(what) ?? "a permanent"} to sacrifice"
                : $"Choose {count} {SacrificeNounWords.Print(what, plural: true) ?? "permanents"} to sacrifice";

        // CR 101.4b. These choices are all of public objects on the battlefield.
        private static string Said(string question, IEnumerable<(Player Player, string Names)> earlier)
        {
            var choices = string.Join(", ", earlier.Where(answer => answer.Names.Length > 0 && !answer.Player.HasLost)
                .Select(answer => $"{answer.Player.Name} chose {answer.Names}"));
            return choices.Length == 0 ? question : $"{question} ({choices})";
        }

        /// <summary>Each of <paramref name="players"/> chooses one permanent they control, and the chosen ones are
        /// sacrificed together (CR 101.4, 701.21a). The one judge of "sacrifices ... of their choice".</summary>
        internal static async ValueTask SacrificeOfTheirChoice(EffectContext context, IReadOnlyList<Player> players,
            ObjectFilter what, Func<Permanent, bool> matches)
        {
            var resolution = context.Resolution;
            var question = Question(what, 1);
            var chosen = await EachPlayer.ChooseAsync<ICard?>(resolution, players, (player, earlier) =>
                SacrificeChoice.Decision(resolution, player, matches,
                    Said(question, earlier.Select(answer => (answer.Player, answer.Answer?.Name ?? ""))))).ConfigureAwait(false);
            await EachPlayer.SacrificeAsync(resolution, chosen).ConfigureAwait(false);
        }

        // "Two creatures", "X lands", "an artifact creature and a nonartifact creature".
        private async ValueTask SacrificeSeveral(EffectContext context, IReadOnlyList<Player> players, int count)
        {
            var resolution = context.Resolution;
            var kinds = Also is null ? null : Kinds(count);
            var chosen = await EachPlayer.ChooseEachInTurnAsync(resolution, players, kinds?.Length ?? 1,
                (player, kind, earlier, own) =>
                {
                    var question = Said(kinds is null ? Question(What, count) : kinds[kind].Description,
                        earlier.Select(answer => (answer.Player, string.Join(" and ", answer.Answer.Select(card => card.Name)))));
                    if (kinds is null) return SacrificeChoice.SomeDecision(resolution, player, Matches, count, question);
                    var open = SacrificeChoice.Eligible(player, permanent => !own.Contains(permanent),
                        new(resolution.SourceCard ?? resolution.Source, IsCost: false));
                    return SacrificeChoice.SomeDecision(resolution, player,
                        SacrificeChoice.CompletingChoices(kinds, kind, open), 1, question);
                }).ConfigureAwait(false);
            await EachPlayer.SacrificeAsync(resolution, [.. chosen.SelectMany(answer =>
                answer.Answer.Select(card => new Decisions.Answered<ICard?>(answer.Player, card)))]).ConfigureAwait(false);
        }
    }
}
