using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Each opponent chooses one permanent they control that <paramref name="What"/> matches as it is now, and the chosen
    /// permanents are sacrificed together (CR 101.4, 110.2, 701.21a). "Nontoken" is a term of the filter (CR 111.1).</summary>
    public sealed record OpponentsSacrifice(ObjectFilter What) : EffectDef
    {
        // The filter names no source and no "you", so it reads the same for every opponent.
        public ObjectFilter What { get; } = LiveDefinition.Supports(What) && LiveDefinition.NeedsNoSource(What)
            ? What : throw new ArgumentException("The filter must describe the permanent alone.", nameof(What));

        internal override bool HasChapterGame => true;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(What) is { } what ? $"new EffectDef.OpponentsSacrifice({what})" : null;

        internal bool Matches(Permanent permanent) =>
            LiveDefinition.Matches(What, new LiveScope(null, null, permanent.ActiveEffects), permanent);

        internal bool HasVictim(SpellEmptinessProbe probe) =>
            ApnapOrdering.Opponents(probe.Ctx, probe.Caster).Any(player => SacrificeChoice.Controlled(player)
                .Any(permanent => Matches(permanent)
                    && SacrificeChoice.CanSacrifice(player, permanent, new(probe.Spell, IsCost: false))));

        internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell => HasVictim;

        internal override double ModeWorth(ModeJudge.View view) => view.OpponentSacrifices(this);

        internal override ValueTask Resolve(EffectContext context) => SacrificeOfTheirChoice(context,
            EachPlayer.OpponentsOf(context.Resolution, context.Controller), What, Matches);

        /// <summary>Each of <paramref name="players"/> chooses one permanent they control, and the chosen ones are
        /// sacrificed together (CR 101.4, 701.21a). The one judge of "sacrifices ... of their choice".</summary>
        internal static async ValueTask SacrificeOfTheirChoice(EffectContext context, IReadOnlyList<Player> players,
            ObjectFilter what, Func<Permanent, bool> matches)
        {
            var resolution = context.Resolution;
            var question = $"Choose {OpponentsSacrificeNontokenEffectFamily.Noun(what) ?? "a permanent"} to sacrifice";
            var chosen = await EachPlayer.ChooseAsync<ICard?>(resolution, players, (player, earlier) =>
            {
                // CR 101.4b. These choices are all of public objects on the battlefield.
                var publicChoices = string.Join(", ", earlier.Where(answer => answer.Answer is not null && !answer.Player.HasLost)
                    .Select(answer => $"{answer.Player.Name} chose {answer.Answer!.Name}"));
                var prompt = publicChoices.Length == 0 ? question : $"{question} ({publicChoices})";
                return SacrificeChoice.Decision(resolution, player, matches, prompt);
            }).ConfigureAwait(false);
            await EachPlayer.SacrificeAsync(resolution, chosen).ConfigureAwait(false);
        }
    }
}
