using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 115.1, 701.14. The printed choice and fight name two target slots and one fight.</summary>
public sealed class TargetedFightEffectFamily : INodeFamily<EffectDef.Fight>
{
    internal const string Mine = "target creature you control";
    internal const string OtherMine = "another " + Mine;
    internal const string Verb = " fights ";
    internal const string Opposed = "target creature an opponent controls";
    internal const string UpToOpposed = "up to one " + Opposed;
    private const string Choose = "choose ";
    private const string ChosenFight = ". You may have the chosen creatures fight each other";
    private const string FightEnds = ". ";
    private const string FighterDeath = " a creature that fought this way dies this turn, you ";

    internal static readonly TargetSpec OtherOwnCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, new TargetRules(NotItsSource: true)));
    internal static readonly TargetSpec OpponentCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None));

    public string Id => "effect.targeted-fight";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Fight);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 601.2c", "CR 608.2b", "CR 608.2d", "CR 701.14"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352986260",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Fight? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        const string optionalFight = Choose + OtherMine + " and " + Opposed + ChosenFight;
        if (text.StartsWith(optionalFight, StringComparison.Ordinal))
        {
            WatchDeathsThisTurn? watch = null;
            if (text.Length != optionalFight.Length)
            {
                var suffix = text[optionalFight.Length..];
                var when = suffix.StartsWith(FightEnds + "Whenever" + FighterDeath, StringComparison.Ordinal)
                    ? "Whenever" : "When";
                var head = FightEnds + when + FighterDeath;
                if (!suffix.StartsWith(head, StringComparison.Ordinal)
                    || grammar.Read<EffectDef.Draw>(NodeKind.Effect, phrase with { Text = suffix[head.Length..] })
                        is not { Count: QuantityDef.Fixed { Value: 1 } } draw) return null;
                watch = new(draw, SaysWhenever: when == "Whenever");
            }
            return new EffectDef.Fight(grammar.DeclareTarget(OtherOwnCreature), grammar.DeclareTarget(OpponentCreature))
            {
                MayFight = true,
                DeathWatch = watch,
            };
        }

        var verb = text.IndexOf(Verb, StringComparison.Ordinal);
        if (verb < 0 || text[..verb] is not (Mine or OtherMine)
            || grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = text[..verb] }) is not { } mine) return null;

        var second = text[(verb + Verb.Length)..];
        var theirs = second switch
        {
            "another target creature" => TargetSpec.CreaturePermanent,
            "target creature you don't control" => TargetSpec.CreaturePermanentYouDontControl,
            Opposed or UpToOpposed => grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = second }),
            _ => null,
        };
        if (theirs is null) return null;
        var first = grammar.DeclareTarget(mine);
        // CR 601.2c. "Another" here names the other participant, not the source of the fight.
        if (second == "another target creature")
            theirs = TargetPhraseFamily.Describe(theirs.DistinctFrom(first));
        return new EffectDef.Fight(first, grammar.DeclareTarget(theirs));
    }

    public string Render(EffectDef.Fight node, IRenderer renderer) =>
        Words(node, renderer.Target(node.First), renderer.Target(node.Second));

    private static string Words(EffectDef.Fight node, TargetSpec mine, TargetSpec theirs)
    {
        var fight = node.MayFight ? $"{Choose}{mine.Description} and {theirs.Description}{ChosenFight}"
            : $"{mine.Description}{Verb}{theirs.Description}";
        if (node.DeathWatch is not { } watch) return fight;
        var head = watch.SaysWhenever ? "Whenever" : "When";
        return fight + FightEnds + head + FighterDeath + Grammar.Engine.Start().Render(NodeKind.Effect, watch.Instruction);
    }

    /// <summary>The spell of a printed fight line: the two targets and the fight.</summary>
    internal static SpellDef? SpellOf(string theirs)
    {
        var session = Grammar.Engine.Start();
        return session.Read<EffectDef.Fight>(NodeKind.Effect, new Phrase(Mine + Verb + theirs)) is { } fight
            ? new SpellDef(new Seq<TargetSpec>(session.Targets), fight)
            : null;
    }

    internal static bool Matches(EffectDef.Fight fight, IReadOnlyList<TargetSpec> targets)
    {
        if (fight is not { First: 0, Second: 1 } || targets is not [var mine, var theirs]) return false;
        var grammar = Grammar.Engine.Start();
        return grammar.Read<EffectDef.Fight>(NodeKind.Effect, new Phrase(Words(fight, mine, theirs))) == fight
            && grammar.Targets.SequenceEqual(targets);
    }

    /// <summary>The source of a fight's two targets, or null when they are not the two this spell declares.</summary>
    internal static (string Mine, string Theirs)? Sources(IReadOnlyList<TargetSpec> targets) =>
        targets is [var mine, { Min: 1, Max: 1 } theirs] && SpellOf(theirs.Description) is { } spell
            && spell.Targets.SequenceEqual(targets)
            && TargetSpecSource.TryWrite(mine) is { } first && TargetSpecSource.TryWrite(theirs) is { } second
                ? (first, second)
                : null;

    /// <summary>The namespaces the sources of the two targets need.</summary>
    internal static readonly string[] SourceNamespaces = ["Majik.Core.CardText.Families", "Majik.Core.Cards.Types", "Majik.Core.Targeting"];
}
