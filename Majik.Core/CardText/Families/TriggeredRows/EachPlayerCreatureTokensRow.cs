using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 101.4, 111.3, 701.7a. Each player creates the same fixed batch, optionally with a blocking restriction.</summary>
internal sealed class EachPlayerCreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "each-player-creature-tokens";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens { EachPlayer: true };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens tokens && CreatureTokenEffectFamily.IsEachPlayersBatch(tokens);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(CreatureTokenEffectFamily.EachPlayerCreates, StringComparison.Ordinal)) return null;
        var body = phrase.Text[CreatureTokenEffectFamily.EachPlayerCreates.Length..];
        var restrictsBlocking = body.EndsWith(CreatureTokenEffectFamily.CannotBlock, StringComparison.Ordinal);
        if (restrictsBlocking) body = body[..^CreatureTokenEffectFamily.CannotBlock.Length];
        if (session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with { Text = "create " + body }) is not { } plain)
            return null;
        var batch = plain with { EachPlayer = true, CannotBlock = restrictsBlocking };
        return Matches(batch) ? batch : null;
    }
}
