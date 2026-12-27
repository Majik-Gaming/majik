using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Exact-X creature exile and one fixed creature token per actual exile (CR 107.3, 608.2h, 701.13a).</summary>
internal sealed class TokensForExiledCreaturesSpellRow : SpellInstructionRow
{
    private const string Exile = "exile ";
    private const string Targets = "X target creatures";
    private const string Rider = ". For each creature exiled this way, its controller creates ";
    private const string Create = "create ";
    private static readonly TargetSpec ExactCreatures = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 0, int.MaxValue, TargetRules.None).ExactlyX());

    internal override string Id => "tokens-for-exiled-creatures";
    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Exile " + Targets + Rider, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        const string head = Exile + Targets + Rider;
        if (!words.Text.StartsWith(head, StringComparison.Ordinal)) return null;
        if (grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect,
                words with { Text = Create + words.Text[head.Length..] }) is not { } token || !ReadsToken(token))
            return null;
        return RemovalPhrase.Read(words, Targets, grammar, exactX: true) is { } who
            ? new EffectDef.TokensForExiledCreatures(new EffectDef.Exile(who), token) : null;
    }

    private static bool ReadsToken(EffectDef.CreateCreatureTokens token) => CreatureTokenEffectFamily.IsFixedSingle(token);

    internal override bool Accepts(SpellDef spell) =>
        spell is
        {
            Targets: [var slot],
            Effect: EffectDef.TokensForExiledCreatures
            {
                ExileStep: { Who: Affected.Target { Slot: 0, Distributive: true, JoinedSource: null }, ForLinked: false },
                Token: var token,
            },
        } && slot == ExactCreatures && ReadsToken(token);

    internal override string Render(SpellDef spell)
    {
        var effect = (EffectDef.TokensForExiledCreatures)spell.Effect;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        var target = RemovalPhrase.Write(effect.ExileStep.Who, session).Text;
        var token = session.Render(NodeKind.Effect, effect.Token);
        return Exile + target + Rider + token[Create.Length..];
    }
}
