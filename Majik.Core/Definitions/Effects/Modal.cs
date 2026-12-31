using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>"Choose one. If you control a commander as you cast this spell, you may choose both instead." The
/// <see cref="EffectDef.Modal.Max"/> printed is the most that can ever be chosen; <paramref name="Otherwise"/> is the most
/// while <paramref name="Condition"/> does not hold. It is read once, as the modes are announced (CR 601.2b, 700.2).</summary>
public sealed record ModeLimit : IDefinitionData
{
    public ModeLimit(ConditionDef condition, int otherwise)
    {
        ArgumentNullException.ThrowIfNull(condition);
        // A spell being cast is no permanent: only a condition about players and what they control can be judged for it.
        if (!condition.AsksOnlyPlayers)
            throw new ArgumentException($"{condition.GetType().Name} cannot be judged for a player alone.", nameof(condition));
        Condition = condition;
        Otherwise = otherwise;
    }

    public ConditionDef Condition { get; }

    public int Otherwise { get; }
}

public abstract partial record EffectDef
{
    /// <summary>"Choose one -": the modes chosen as the spell or ability was announced (CR 700.2), done in
    /// the order printed (CR 608.2c). A mode's targets are its own (CR 700.2c): the stack entry
    /// lays them out mode by mode, and a mode reads its own slots.</summary>
    public sealed record Modal : EffectDef
    {
        public Modal(int min, int max, Seq<ModeDef> modes, ModeLimit? limit = null)
        {
            if (modes.Count < 2) throw new ArgumentException("A modal spell has at least two modes.", nameof(modes));
            if (min < 0 || min > max) throw new ArgumentException($"Cannot choose {min} to {max} modes.", nameof(min));
            if (max > modes.Count) throw new ArgumentException($"Cannot choose {max} of {modes.Count} modes.", nameof(max));
            if (limit is not null && (limit.Otherwise < Math.Max(1, min) || limit.Otherwise >= max))
                throw new ArgumentException($"The most without the condition, {limit.Otherwise}, is not from {Math.Max(1, min)} to below {max}.", nameof(limit));
            Min = min;
            Max = max;
            Modes = modes;
            Limit = limit;
        }

        public int Min { get; }

        public int Max { get; }

        public Seq<ModeDef> Modes { get; }

        internal override bool IncludesDamage(Func<DealDamage, bool> includes) =>
            Modes.Any(mode => mode.Effect.IncludesDamage(includes));

        internal override TriggerOffer EventAmountNeeds
        {
            get
            {
                var needs = TriggerOffer.None;
                for (var index = 0; index < Modes.Count; index++)
                    needs |= Modes[index].Effect.EventAmountNeeds;
                return needs;
            }
        }

        internal override bool NamesTriggeringCast
        {
            get
            {
                for (var index = 0; index < Modes.Count; index++)
                    if (Modes[index].Effect.NamesTriggeringCast) return true;
                return false;
            }
        }

        /// <summary>Null: <see cref="Max"/> can always be chosen.</summary>
        public ModeLimit? Limit { get; }

        internal override bool MakesAnnouncedTokens
        {
            get
            {
                for (var index = 0; index < Modes.Count; index++)
                    if (Modes[index].Effect.MakesAnnouncedTokens) return true;
                return false;
            }
        }

        // CR 700.2c. A generated mode derives its prompt from the typed effect and its own targets.
        internal static Modal ChooseOne(params EffectDef[] effects) => new(1, 1, Seq.Of(
            effects.Select(effect => CreateMode(default, effect)).ToArray()));

        /// <summary>A mode whose words are derived from its typed records; <paramref name="self"/> is the card's name,
        /// for words that say what deals the damage (CR 201.5).</summary>
        internal static ModeDef CreateMode(Seq<TargetSpec> targets, EffectDef effect, string? self = null) =>
            new(ModeText(targets, effect, self), targets, effect);

        private static string ModeText(Seq<TargetSpec> targets, EffectDef effect, string? self = null)
        {
            // The words of the family that reads the paragraph as a spell of its own.
            if (self is not null)
            {
                var spell = new SpellDef(targets, effect);
                foreach (var family in DefinitionGenerator.Readers)
                    if (family.PrintSpell(spell, self) is { } words) return Once(words);
            }
            if (targets is [var target] && effect is Destroy
                { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, CantBeRegenerated: false })
                return $"Destroy {target.Description}.";
            if (CommanderChoiceSpellFamily.PrintMode(targets, effect) is { } printed) return printed;

            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(targets);
            return Once(SliceInfo.Sentence(renderer.Render(NodeKind.Effect, effect)) + ".");
        }

        // A quotation that ends the sentence carries its period inside.
        private static string Once(string words) =>
            words.EndsWith(".\".", StringComparison.Ordinal) ? words[..^1] : words;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            // A limited modal is written by the targeted form, targets or none: never without its limit.
            if (Limit is not null) return TargetedSourceIn(writer);
            if (Min != 1 || Max != 1 || Modes.Any(mode => mode.Targets.Count != 0)) return null;
            var sources = new List<string>(Modes.Count);
            foreach (var mode in Modes)
            {
                if (mode.Effect.SourceIn(writer) is not { } source || mode.Text != Words(mode, self: null)) return null;
                sources.Add(source);
            }
            return $"EffectDef.Modal.ChooseOne({string.Join(", ", sources)})";
        }

        internal string? TargetedSourceIn(DefinitionSourceWriter writer)
        {
            var limit = "";
            if (Limit is not null)
            {
                if (writer.Condition(Limit.Condition) is not { } condition) return null;
                limit = $", new ModeLimit({condition}, {DefinitionLiterals.Number(Limit.Otherwise)})";
            }
            var sources = new List<string>(Modes.Count);
            foreach (var mode in Modes)
            {
                if (mode.Effect.SourceIn(writer) is not { } source
                    || ModeTargetsSource(mode, writer) is not { } targets
                    || SelfArgument(mode, writer) is not { } self) return null;
                sources.Add($"EffectDef.Modal.CreateMode({targets}, {source}{self})");
            }
            return $"new EffectDef.Modal({DefinitionLiterals.Number(Min)}, {DefinitionLiterals.Number(Max)}, Seq.Of(\n                {string.Join(",\n                ", sources)}){limit})";
        }

        // The argument that gives a mode its words back: none, or the card's name; null when neither does.
        private static string? SelfArgument(ModeDef mode, DefinitionSourceWriter writer)
        {
            if (Words(mode, self: null) == mode.Text) return "";
            return Words(mode, writer.CardName) == mode.Text ? ", CardName" : null;
        }

        private static string? Words(ModeDef mode, string? self)
        {
            try { return ModeText(mode.Targets, mode.Effect, self); }
            catch (InvalidOperationException) { return null; }
        }

        private static string? ModeTargetsSource(ModeDef mode, DefinitionSourceWriter writer)
        {
            var targets = mode.Targets;
            if (targets.Count == 0) return "default";
            var sources = new List<string>(targets.Count);
            foreach (var target in targets)
            {
                if (TargetSpecSource.TryWrite(target, writer, mode.Effect, sources.Count) is not { } source) return null;
                writer.Namespaces.UnionWith(TargetSpecSource.NamespacesOf(source));
                if (source.Contains("ZoneType.", StringComparison.Ordinal)) writer.Namespaces.Add("Majik.Core.Zones");
                sources.Add(source);
            }
            writer.Namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.CardText.Families"]);
            return $"Seq.Of({string.Join(", ", sources)})";
        }

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Modes.Any(mode => mode.Effect.CausesWatchedAction(trigger));

        internal override bool ContainsModalChoice => true;

        // Before the modes are chosen: some mode would change something (CR 700.2). One that can't say counts as yes.
        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell
        {
            get
            {
                var checks = Modes.Select(mode => mode.Effect.WouldChangeSpell).ToArray();
                return checks.Any(check => check is null) ? null : probe => checks.Any(check => check!(probe));
            }
        }

        // Which mode is not chosen yet: the one that takes the most.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Modes.Max(mode => mode.Effect.CardsTakenFromLibrary(probe, player));

        public override bool TakesLife() => Modes.Any(mode => mode.Effect.TakesLife());

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Modes.Min(mode => mode.Effect.LifeChange(probe, player));

        internal override IEnumerable<LinkDef> Links => Modes.SelectMany(mode => mode.Effect.Links);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var offsets = ModalTargetLayout.Offsets(Modes.Select(mode => mode.Targets.Count).ToArray(), out _);
            // CR 702.42a: the announced choices can exceed the printed limit.
            foreach (var mode in ChosenModes.InPrintedOrder(context.ChosenModes, Modes.Count, Modes.Count))
            {
                var own = context.ForMode(mode, offsets[mode], Math.Max(1, Modes[mode].Targets.Count));
                await Modes[mode].Effect.Resolve(own).ConfigureAwait(false);
            }
        }
    }
}
