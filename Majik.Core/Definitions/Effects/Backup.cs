using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// CR 702.165a — the effect of one backup ability: N +1/+1 counters on the target creature, and if that is another
    /// creature it also gains <see cref="Abilities"/> until end of turn. The abilities are the ones printed below the
    /// backup ability, held as data, so what the ability gives is fixed before it is on the stack (CR 702.165c–d):
    /// nothing the source gains or loses later changes it.
    /// </summary>
    public sealed record Backup : EffectDef
    {
        /// <summary>The keyword's name (CR 702.165).</summary>
        public const string Keyword = "Backup";

        private static readonly Affected.Target Chosen = new(0);

        public Backup(int count, Seq<AbilityDef> abilities)
        {
            if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Backup has a positive number.");
            if (abilities.Count == 0) throw new ArgumentException("At least one ability.", nameof(abilities));
            if (abilities.Any(a => a is not AbilityDef.Keyword { Value: null }))
                throw new ArgumentException("Backup grants keywords without a number so far.", nameof(abilities));
            Count = count;
            Abilities = abilities;
        }

        public int Count { get; }

        /// <summary>The abilities the other creature gains, in printed order.</summary>
        public Seq<AbilityDef> Abilities { get; }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Layers", $"new EffectDef.Backup({DefinitionLiterals.Number(Count)}, Seq.Of<AbilityDef>("
                + string.Join(", ", Abilities.OfType<AbilityDef.Keyword>()
                    .Select(k => $"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})"))
                + "))");

        // Counters and abilities both help the creature chosen (#6290).
        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff | Cards.BotIntent.BenefitsTarget;

        internal override async ValueTask Resolve(EffectContext context)
        {
            // CR 702.165a — "another" is another than the creature the ability is from. A creature that backs itself
            // up gains nothing, whether or not it still has the abilities.
            var another = context.Target(0) is { } target && !ReferenceEquals(target, context.Source);
            await new PutCounters(Chosen, CounterType.PlusOnePlusOne, Count).Resolve(context).ConfigureAwait(false);
            if (another)
                await new GrantKeywords(Chosen, new Seq<AbilityDef.Keyword>(Abilities.OfType<AbilityDef.Keyword>()),
                    DurationDef.UntilEndOfTurn).Resolve(context).ConfigureAwait(false);
        }
    }
}
