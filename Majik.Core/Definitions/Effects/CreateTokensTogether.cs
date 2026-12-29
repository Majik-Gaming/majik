using System.Collections.Immutable;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Several kinds of tokens created by one instruction under one player's control (CR 608.2h, 701.7a).
    /// The constituent clauses describe what to create in one event (CR 614.5).</summary>
    public sealed record CreateTokensTogether : EffectDef
    {
        public CreateTokensTogether(Seq<EffectDef> parts, Seq<string> joins)
        {
            if (parts.Count < 2 || joins.Count != parts.Count - 1 || !parts.All(Supports)
                || joins.Any(join => join is not (", " or " and " or ", and ")))
                throw new ArgumentException("A creation must have two or more compatible token clauses.");
            Parts = parts;
            Joins = joins;
        }

        public Seq<EffectDef> Parts { get; }
        public Seq<string> Joins { get; }

        internal static bool Supports(EffectDef effect) => effect is
            CreateCreatureTokens { EachPlayer: false, Fate: null, GrantedHaste: null, TappedAndAttacking: false,
                OpponentMultiplier: null, Count: not QuantityDef.OpponentsAttackedThisTurn }
            or CreatePredefinedTokens { Creator: null, ExplicitYou: false, Investigate: false };

        internal override bool ReadsAnnouncedX => Parts.Any(part => part.ReadsAnnouncedX);

        internal override TriggerOffer EventAmountNeeds =>
            Parts.Aggregate(TriggerOffer.None, (offers, part) => offers | part.EventAmountNeeds);

        internal override Cards.BotIntent Intent => Cards.BotIntent.Token;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) => 0;
        public override bool TakesLife() => false;
        public override int LifeChange(LibraryTakeProbe probe, Player player) => 0;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var parts = Parts.Select(part => part.SourceIn(writer)).ToArray();
            if (parts.Contains(null)) return null;
            var joins = Joins.Select(DefinitionLiterals.Literal);
            return $"new EffectDef.CreateTokensTogether(Seq.Of<EffectDef>({string.Join(", ", parts)}), Seq.Of({string.Join(", ", joins)}))";
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var parts = ImmutableArray.CreateBuilder<TokenCreationPart>(Parts.Count);
            foreach (var part in Parts)
            {
                if (part is CreateCreatureTokens creature)
                {
                    var count = creature.Count.Evaluate(context);
                    if (count > 0)
                        parts.Add(new(creature.TokenSpec(creature.BodySize?.Evaluate(context)), count, creature.EntersTapped));
                }
                else if (part is CreatePredefinedTokens predefined)
                {
                    var count = predefined.Count.Evaluate(context);
                    if (count > 0)
                        parts.Add(new(TokenFactory.PredefinedSpec(predefined.Token), count, predefined.Tapped));
                }
            }
            return TokenFactory.CreateTogetherAsync(context.Controller, parts.ToImmutable(), context.Resolution);
        }
    }
}
