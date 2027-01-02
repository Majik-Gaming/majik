using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"You lose 2 life", "each opponent loses 1 life", "that player loses 1 life", "target player loses 3 life" and "target opponent loses 3 life"
/// as one instruction of a line of several (CR 119.3, 608.2c; <see cref="OrderedSteps"/>). A frame reads the
/// same words through its instruction row.</summary>
public sealed class LoseLifeEffectFamily : INodeFamily<EffectDef.LoseLife>
{
    private const string You = "you lose ";
    private const string EachOpponent = "each opponent loses ";
    private const string EachPlayer = "each player loses ";
    private const string Suffix = " life";
    private const string Loses = " loses ";
    internal const string Defender = NamedPlayerWords.Defender + "loses ";
    internal const string ItsController = NamedPlayerWords.ItsController + "loses ";
    internal const string ThatCreaturesController = NamedPlayerWords.ThatCreaturesController + "loses ";
    private const string ThatPlayer = "that player loses ";
    private const string They = "they lose ";

    public string Id => "effect.lose-life";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.LoseLife);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.3", "CR 119.8", "CR 608.2b", "CR 608.2c", "CR 614.1", "CR 800.4a"],
        Item = OrderedSteps.Item,
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.LoseLife? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (phrase.AsStep && CountedSentence.Life(phrase, grammar) is var (head, counted)) return Counted(phrase, grammar, head, counted);
        if (!phrase.AsStep || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var body = text[..^Suffix.Length];
        if (body.StartsWith(Defender, StringComparison.Ordinal))
            return EventRole(LifeLosers.DefendingPlayer, body[Defender.Length..]);
        if (body.StartsWith(ItsController, StringComparison.Ordinal))
            return EventRole(LifeLosers.ItsController, body[ItsController.Length..]);
        if (body.StartsWith(ThatCreaturesController, StringComparison.Ordinal))
            return EventRole(LifeLosers.ThatCreaturesController, body[ThatCreaturesController.Length..]);
        if (body.StartsWith(ThatPlayer, StringComparison.Ordinal)) return EventsPlayer(phrase, grammar, body[ThatPlayer.Length..], false);
        if (body.StartsWith(They, StringComparison.Ordinal)) return EventsPlayer(phrase, grammar, body[They.Length..], true);
        if (body.StartsWith(You, StringComparison.Ordinal))
            return Amount(phrase, grammar, body[You.Length..]) is { } yours ? new(LifeLosers.You, yours) : null;
        if (body.StartsWith(EachOpponent, StringComparison.Ordinal))
            return Amount(phrase, grammar, body[EachOpponent.Length..]) is { } theirs ? new(LifeLosers.EachOpponent, theirs) : null;
        if (body.StartsWith(EachPlayer, StringComparison.Ordinal))
            return Amount(phrase, grammar, body[EachPlayer.Length..]) is QuantityDef.Fixed all
                ? new(LifeLosers.EachPlayer, all) : null;
        var at = body.IndexOf(Loses, StringComparison.Ordinal);
        if (at < 0 || !body.StartsWith("target ", StringComparison.Ordinal)) return null;
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = body[..at] }) is not { } target
            || !IsPlayer(target) || Amount(phrase, grammar, body[(at + Loses.Length)..]) is not { } lost) return null;
        return new(LifeLosers.Target, lost, grammar.DeclareTarget(target));

        EffectDef.LoseLife? EventRole(LifeLosers who, string words) =>
            phrase.Referent == Referent.TriggeringPermanent && grammar.Targets.Count == 0
                && Amount(phrase, grammar, words) is { } loss
                && (loss is QuantityDef.Fixed || QuantityDef.TriggeringEventAmount.IsDamage(loss))
                ? new(who, loss) : null;
    }

    // After a target of the same sentence the words mean the target, which this does not read (CR 608.2c).
    private static EffectDef.LoseLife? EventsPlayer(Phrase phrase, IGrammar grammar, string words, bool they) =>
        grammar.Targets.Count == 0 && Amount(phrase, grammar, words) is { } lost
            && (lost is QuantityDef.Fixed || QuantityDef.TriggeringEventAmount.IsDamage(lost))
            ? new(LifeLosers.ThatPlayer, lost, They: they) : null;

    private static EffectDef.LoseLife? Counted(Phrase phrase, IGrammar grammar, string head, QuantityDef amount)
    {
        if (amount is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.RecipientsLifeLost } && head + " " != EachOpponent)
            return null;
        if (head + " " == You) return new(LifeLosers.You, amount);
        if (head + " " == EachOpponent) return new(LifeLosers.EachOpponent, amount);
        if (head + " " == EachPlayer) return new(LifeLosers.EachPlayer, amount);
        if (head + " " is ItsController or ThatCreaturesController && phrase.Referent == Referent.TriggeringPermanent)
            return new(head + " " == ItsController ? LifeLosers.ItsController : LifeLosers.ThatCreaturesController, amount);
        if (head + " " is ThatPlayer or They && phrase.Referent == Referent.TriggeringPlayer)
            return new(LifeLosers.ThatPlayer, amount, They: head + " " == They);
        const string verb = " loses";
        if (!head.StartsWith("target ", StringComparison.Ordinal) || !head.EndsWith(verb, StringComparison.Ordinal)
            || grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = head[..^verb.Length] }) is not { } target
            || !IsPlayer(target)) return null;
        return new(LifeLosers.Target, amount, grammar.DeclareTarget(target));
    }

    internal static bool IsPlayer(TargetSpec target) => target == TargetSpec.Player() || target == TargetSpec.Opponent();

    private static QuantityDef? Amount(Phrase phrase, IGrammar grammar, string words) =>
        grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = words });

    public string Render(EffectDef.LoseLife node, IRenderer renderer)
    {
        if (CountedSentence.IsAmount(node.Amount))
        {
            var head = node.Who switch
            {
                LifeLosers.You => You,
                LifeLosers.EachOpponent => EachOpponent,
                LifeLosers.EachPlayer => EachPlayer,
                LifeLosers.ItsController => ItsController,
                LifeLosers.ThatCreaturesController => ThatCreaturesController,
                LifeLosers.ThatPlayer => node.They ? They : ThatPlayer,
                _ => IsPlayer(renderer.Target(node.Slot))
                    ? $"{(renderer.Target(node.Slot) == TargetSpec.Opponent() ? "target opponent" : "target player")}{Loses}"
                    : throw new InvalidOperationException($"{Id} does not write {node}."),
            };
            return CountedSentence.PrintLife(head.TrimEnd(), node.Amount, renderer);
        }

        var amount = renderer.Render(NodeKind.Quantity, node.Amount) + Suffix;
        return node.Who switch
        {
            LifeLosers.EachPlayer => EachPlayer + amount,
            LifeLosers.DefendingPlayer => Defender + amount,
            LifeLosers.ItsController => ItsController + amount,
            LifeLosers.ThatCreaturesController => ThatCreaturesController + amount,
            LifeLosers.ThatPlayer => (node.They ? They : ThatPlayer) + amount,
            LifeLosers.You => You + amount,
            LifeLosers.EachOpponent => EachOpponent + amount,
            _ => IsPlayer(renderer.Target(node.Slot))
                ? $"{(renderer.Target(node.Slot) == TargetSpec.Opponent() ? "target opponent" : "target player")}{Loses}{amount}"
                : throw new InvalidOperationException($"{Id} does not write {node}."),
        };
    }
}
