using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public enum NontokenSacrificeKind
    {
        Permanent,
        Creature,
        Artifact,
        Enchantment,
        ArtifactOrEnchantment,
        CreatureOrPlaneswalker,
    }

    /// <summary>Each opponent chooses one eligible permanent they control (CR 101.4, 110.2, 111.1, 701.21a).</summary>
    public sealed record OpponentsSacrificeNontoken(NontokenSacrificeKind Kind) : EffectDef
    {
        internal override bool HasChapterGame => true;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.OpponentsSacrificeNontoken(EffectDef.NontokenSacrificeKind.{Kind})";

        internal bool Matches(Permanent permanent) => !permanent.IsToken && Kind switch
        {
            NontokenSacrificeKind.Permanent => true,
            NontokenSacrificeKind.Creature => SacrificeChoice.IsCreature(permanent),
            NontokenSacrificeKind.Artifact => CurrentCharacteristics.HasType(permanent, CardType.Artifact),
            NontokenSacrificeKind.Enchantment => CurrentCharacteristics.HasType(permanent, CardType.Enchantment),
            NontokenSacrificeKind.ArtifactOrEnchantment => CurrentCharacteristics.HasType(permanent, CardType.Artifact)
                || CurrentCharacteristics.HasType(permanent, CardType.Enchantment),
            NontokenSacrificeKind.CreatureOrPlaneswalker => SacrificeChoice.IsCreatureOrPlaneswalker(permanent),
            _ => false,
        };

        internal bool HasVictim(SpellEmptinessProbe probe) =>
            ApnapOrdering.Opponents(probe.Ctx, probe.Caster).Any(player => SacrificeChoice.Controlled(player)
                .Any(permanent => Matches(permanent)
                    && SacrificeChoice.CanSacrifice(player, permanent, new(probe.Spell, IsCost: false))));

        internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell => HasVictim;

        internal override double ModeWorth(ModeJudge.View view) => view.OpponentSacrifices(this);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var opponents = EachPlayer.OpponentsOf(resolution, context.Controller);
            var question = $"Choose a nontoken {CardText.Families.OpponentsSacrificeNontokenEffectFamily.Noun(Kind)} to sacrifice";
            var chosen = await EachPlayer.ChooseAsync<ICard?>(resolution, opponents, (player, earlier) =>
            {
                // CR 101.4b. These choices are all of public objects on the battlefield.
                var publicChoices = string.Join(", ", earlier.Where(answer => answer.Answer is not null && !answer.Player.HasLost)
                    .Select(answer => $"{answer.Player.Name} chose {answer.Answer!.Name}"));
                var prompt = publicChoices.Length == 0 ? question : $"{question} ({publicChoices})";
                return SacrificeChoice.Decision(resolution, player, Matches, prompt);
            }).ConfigureAwait(false);
            await EachPlayer.SacrificeAsync(resolution, chosen).ConfigureAwait(false);
        }
    }
}
