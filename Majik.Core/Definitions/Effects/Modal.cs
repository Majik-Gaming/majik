using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Choose one -": the modes chosen as the spell or ability was announced (CR 700.2), done in
    /// the order printed (CR 700.2d). A mode's targets are its own (CR 700.2c): the stack entry
    /// lays them out mode by mode, and a mode reads its own slots.</summary>
    public sealed record Modal : EffectDef
    {
        public Modal(int min, int max, Seq<ModeDef> modes)
        {
            if (modes.Count < 2) throw new ArgumentException("A modal spell has at least two modes.", nameof(modes));
            if (min < 0 || min > max) throw new ArgumentException($"Cannot choose {min} to {max} modes.", nameof(min));
            if (max > modes.Count) throw new ArgumentException($"Cannot choose {max} of {modes.Count} modes.", nameof(max));
            Min = min;
            Max = max;
            Modes = modes;
        }

        public int Min { get; }

        public int Max { get; }

        public Seq<ModeDef> Modes { get; }

        // CR 700.2c. A generated mode derives its prompt from the typed effect and its own targets.
        internal static Modal ChooseOne(params EffectDef[] effects) => new(1, 1, Seq.Of(
            effects.Select(effect => CreateMode(default, effect)).ToArray()));

        internal static ModeDef CreateMode(Seq<TargetSpec> targets, EffectDef effect) =>
            new(ModeText(targets, effect), targets, effect);

        private static string ModeText(Seq<TargetSpec> targets, EffectDef effect)
        {
            if (targets is [var target] && effect is Destroy
                { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, CantBeRegenerated: false })
                return $"Destroy {target.Description}.";

            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(targets);
            return SliceInfo.Sentence(renderer.Render(NodeKind.Effect, effect)) + ".";
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Min != 1 || Max != 1 || Modes.Any(mode => mode.Targets.Count != 0)) return null;
            var sources = new List<string>(Modes.Count);
            foreach (var mode in Modes)
            {
                if (mode.Effect.SourceIn(writer) is not { } source || mode.Text != ModeText(default, mode.Effect)) return null;
                sources.Add(source);
            }
            return $"EffectDef.Modal.ChooseOne({string.Join(", ", sources)})";
        }

        internal string? TargetedSourceIn(DefinitionSourceWriter writer)
        {
            if (Min != 1 || Max != 1 || Modes.All(mode => mode.Targets.Count == 0)) return null;
            var sources = new List<string>(Modes.Count);
            foreach (var mode in Modes)
            {
                if (mode.Effect.SourceIn(writer) is not { } source
                    || ModeTargetsSource(mode.Targets, writer) is not { } targets
                    || mode.Text != ModeText(mode.Targets, mode.Effect)) return null;
                sources.Add($"EffectDef.Modal.CreateMode({targets}, {source})");
            }
            return $"new EffectDef.Modal(1, 1, Seq.Of(\n                {string.Join(",\n                ", sources)}))";
        }

        private static string? ModeTargetsSource(Seq<TargetSpec> targets, DefinitionSourceWriter writer)
        {
            if (targets.Count == 0) return "default";
            var sources = new List<string>(targets.Count);
            foreach (var target in targets)
            {
                if (TargetSpecSource.TryWrite(target, writer) is not { } source) return null;
                writer.Namespaces.UnionWith(TargetSpecSource.NamespacesOf(source));
                sources.Add(source);
            }
            writer.Namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.CardText.Families"]);
            return $"Seq.Of({string.Join(", ", sources)})";
        }

        internal override bool ContainsModalChoice => true;

        internal override IEnumerable<LinkDef> Links => Modes.SelectMany(mode => mode.Effect.Links);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var offsets = ModalTargetLayout.Offsets(Modes.Select(mode => mode.Targets.Count).ToArray(), out _);
            foreach (var mode in ChosenModes.InPrintedOrder(context.ChosenModes, Modes.Count, Max))
            {
                var own = context.ForMode(mode, offsets[mode], Math.Max(1, Modes[mode].Targets.Count));
                await Modes[mode].Effect.Resolve(own).ConfigureAwait(false);
            }
        }
    }
}
