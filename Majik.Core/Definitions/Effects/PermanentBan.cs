using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 400.7, 602.5, 611.2. Restrict the objects chosen at resolution for the printed duration.</summary>
    public sealed record PermanentBan(Affected Who, Seq<RuleChange> Rules, DurationDef Duration) : EffectDef
    {
        internal static Seq<RuleChange> Detained { get; } =
            Seq.Of<RuleChange>(new RuleChange.CantAttack(), new RuleChange.CantBlock(), new RuleChange.CantActivate(false));

        internal override Affected PermanentForFollowingStep() => Who;

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Ban(this);

        internal override string? PermanentStepWords(string subject, bool continues) =>
            continues && subject == "it" ? OrderedSteps.PermanentBanWords(this) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || writer.Duration(Duration) is not { } duration) return null;
            var rules = Rules.Select(rule => StaticClause.CombatSource(rule, writer)).ToArray();
            if (rules.Contains(null)) return null;
            return writer.Using("Majik.Core.Layers",
                $"new EffectDef.PermanentBan({who}, Seq.Of<RuleChange>({string.Join(", ", rules)}), {duration})");
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            Apply(Who.Resolve(context).OfType<Permanent>(), context.Controller);
            return ValueTask.CompletedTask;
        }

        internal void Apply(IEnumerable<Permanent> recipients, Players.Player controller)
        {
            if (controller.Game?.Services.Effects is not { } effects) return;
            using var together = effects.ChangeTogether();
            foreach (var permanent in recipients)
                if (permanent.IsPresentOnBattlefield)
                    foreach (var rule in Rules)
                        effects.Register(RuleEffects.PermanentBan(permanent, rule, Duration, controller));
        }
    }
}
