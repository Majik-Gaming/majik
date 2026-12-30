using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Reads a delayed frame using the existing trigger event and instruction rows (CR 603.7b).</summary>
public sealed class RepeatThisTurnFamily : INodeFamily<EffectDef.RepeatThisTurn>
{
    private const string Until = "Until end of turn, ";
    private const string Whenever = "Whenever ";
    private const string ThisTurn = " this turn";
    private const string Comma = ", ";

    public string Id => "effect.repeat-this-turn";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.RepeatThisTurn);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 514.2", "CR 603.7b", "CR 603.7d", "CR 603.7e") with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352986205",
    };

    internal static bool Candidate(string words) =>
        words.StartsWith("Until end of turn, whenever ", StringComparison.OrdinalIgnoreCase)
        || words.StartsWith(Whenever, StringComparison.OrdinalIgnoreCase)
            && words.Contains(ThisTurn + Comma, StringComparison.Ordinal);

    public EffectDef.RepeatThisTurn? Read(Phrase phrase, IGrammar grammar)
    {
        if (!Candidate(phrase.Text)) return null;
        var words = SliceInfo.Sentence(phrase.Text.TrimEnd('.'));
        var leading = words.StartsWith(Until, StringComparison.Ordinal);
        if (leading) words = SliceInfo.Sentence(words[Until.Length..]);

        for (var cut = words.IndexOf(Comma, StringComparison.Ordinal); cut > 0;
            cut = words.IndexOf(Comma, cut + Comma.Length, StringComparison.Ordinal))
        {
            var head = words[..cut];
            if (!leading)
            {
                if (!head.EndsWith(ThisTurn, StringComparison.Ordinal)) continue;
                head = head[..^ThisTurn.Length];
            }

            // The delayed ability declares its own targets when it fires (CR 603.3d).
            var session = Grammar.Engine.Start(phrase.Card);
            if (session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(head, phrase.Card)) is not { } trigger
                || !WatchedEventPartition.Watches(trigger)
                || WatchedEventPartition.Read(phrase, session, trigger, words[(cut + Comma.Length)..], word: null)
                    is not { Node: var frame }
                || !Proved(frame)) continue;
            return new(frame, UntilEndOfTurn: leading);
        }
        return null;
    }

    // Each admitted pair also has a game across the registration boundary. Ordinary triggered
    // frame proofs alone don't establish when a spell must resolve for a later event to count.
    internal static bool Proved(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: CostSpellFilter.Type { Value: Cards.Types.CardType.Creature },
            Nth: null, ManaValue: null, TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.None },
        Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } },
        Targets.Count: 0,
        If: null,
        Optional: false,
    } || frame is
    {
        When: TriggerDef.ObjectHitsAPlayer { To: TriggerPlayer.You },
        Effect: EffectDef.Instructions
        {
            Steps: [EffectDef.Destroy { Who: Affected.TriggeringPermanent, CantBeRegenerated: false },
                EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed } tokens],
        },
        Targets.Count: 0,
        If: null,
        Optional: false,
    } && CreatureTokensRow.MatchesBatch(tokens);

    public string Render(EffectDef.RepeatThisTurn node, IRenderer renderer)
    {
        var session = Grammar.Engine.Start();
        var head = session.Render(NodeKind.Trigger, node.Trigger.When);
        var frame = session.Render(NodeKind.Ability, node.Trigger).TrimEnd('.');
        return node.UntilEndOfTurn
            ? SliceInfo.Lower(Until) + SliceInfo.Lower(frame)
            : SliceInfo.Lower(head) + ThisTurn + frame[head.Length..];
    }
}
