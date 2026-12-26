using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "Create [a number of] [tapped] [predefined] token(s)", or "investigate" (CR 111.10, 701.7a, 701.16a): the ability's
    /// controller creates them through the one creation path, <see cref="CreatePredefinedTokenEffect"/>, as one creation a
    /// token doubler replaces (CR 614.1a, 614.16). It names the token and adds nothing: what the token is and does is the rule
    /// of <see cref="PredefinedToken"/>, the same for every card. A Role is created attached to a creature, so it is another
    /// node's (CR 111.10j to 111.10r).
    /// </summary>
    /// <param name="Count">How many; the number is read where the ability resolves (CR 608.2h).</param>
    /// <param name="Token">The predefined token, no Role.</param>
    /// <param name="Tapped">Whether they are created tapped.</param>
    /// <param name="Investigate">The instruction is "investigate": each is a Clue created by investigating (CR 701.16a), which
    /// "whenever you investigate" sees. Only a Clue is, and it is never tapped.</param>
    public sealed record CreatePredefinedTokens(
        QuantityDef Count, PredefinedToken Token, bool Tapped = false, bool Investigate = false) : EffectDef
    {
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => 1;

        internal override TriggerOffer EventAmountNeeds => Count is QuantityDef.TriggeringCombatDamage
            ? TriggerOffer.NewToken | TriggerOffer.CombatDamageAmount : TriggerOffer.None;

        public PredefinedToken Token { get; } = Check(Token, Tapped, Investigate);
        public bool Tapped { get; } = Tapped;
        public bool Investigate { get; } = Investigate;

        /// <summary>The instruction spells out its controller as "you create" (CR 109.5).</summary>
        public bool ExplicitYou { get; init; }

        private static PredefinedToken Check(PredefinedToken token, bool tapped, bool investigate)
        {
            ArgumentNullException.ThrowIfNull(token);
            if (token.IsAura)
                throw new ArgumentException($"A {token.Name} token is created attached to a creature (CR 111.10j to 111.10r).", nameof(token));
            if (investigate && (token != PredefinedToken.Clue || tapped))
                throw new ArgumentException("To investigate is to create an untapped Clue token (CR 701.16a).", nameof(investigate));
            return token;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Count is QuantityDef.TriggeringCombatDamage
                && (Investigate || !CardText.Families.PredefinedTokensEffectFamily.SupportsCombatDamage(Token))) return null;
            if (Count.SourceIn(writer) is not { } count) return null;
            var tapped = Tapped ? ", Tapped: true" : "";
            var investigate = Investigate ? ", Investigate: true" : "";
            var wording = ExplicitYou ? " { ExplicitYou = true }" : "";
            return writer.Using("Majik.Core.Tokens", $"new EffectDef.CreatePredefinedTokens({count}, PredefinedToken.{Token.Name}{tapped}{investigate}){wording}");
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            // CR 111.2: the token's controller is the player who controls the ability as it resolves, never its source's.
            if (Investigate)
                await new CreatePredefinedTokenEffect(Token, count, investigate: true)
                    .ExecuteAsync(context.Resolution).ConfigureAwait(false);
            else
                await TokenFactory.CreatePredefinedAsync(Token, context.Controller, count, context.Resolution, Tapped)
                    .ConfigureAwait(false);
        }
    }
}
