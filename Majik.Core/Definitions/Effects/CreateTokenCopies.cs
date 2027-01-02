using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create tokens with an object's copiable values as the instruction resolves (CR 608.2b, 707.2), with the
    /// instruction's exceptions (CR 707.9). The tokens are created at once (CR 111.1, 614.16).</summary>
    internal sealed record CreateTokenCopies(CopiedObject Of, QuantityDef Count, CopyExceptionsDef? Except = null) : EffectDef
    {
        internal CopyCreator? Creator { get; init; }
        internal bool EntersTapped { get; init; }

        /// <summary>The delayed instruction about exactly the tokens this one created (CR 603.7c), a replacement's
        /// included. It is read for tokens "you" create only.</summary>
        internal TokenFate? Fate { get; init; }

        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer is var offer && offer != TriggerOffer.None
            ? TriggerOffer.NewToken | offer : TriggerOffer.None;

        internal override BotIntent Intent => BotIntent.Token;

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure)
        {
            if (departure.Frame.If is not ConditionDef.DepartingPermanent { Test: ObjectFilter.Not { A: ObjectFilter.IsAToken } }
                || departure.Source != departure.Leaving
                || Of is not CopiedObject.ThisObject || Count is not QuantityDef.Fixed count
                || Creator is not (null or { Kind: CopyCreatorKind.You }) || Fate is not null) return;
            var source = departure.Source;
            if (source.HasEffectiveSupertype(CardSupertype.Legendary)) return;
            // Reuse the copy valuation without building a copy snapshot for every projected combat death.
            var value = TokenCopyPolicy.CopyValue(source.GetEffectiveManaValue(), source.PrintedPowerToughness?.Power ?? 0);
            worth.Benefit(departure.Watcher, count.Value * value);
            foreach (var ability in source.Abilities)
                worth.Draw(departure.Watcher, count.Value * EntryReturnPolicy.SelfEntryDraws(ability),
                    departure.Optional);
        }

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.TokenCopies(this);
        internal override (CreateTokenCopies Copies, bool Exiles)? DescribeTokenCopies() => (this, false);

        internal override double? KickedEntryWorth(Game.GameContext game, Permanent entrant) =>
            Of is CopiedObject.ThisObject && EntersTapped
                ? Players.Agents.TokenCopyPolicy.Worth(this, game, static _ => [], entrant) : null;

        internal override string? SelfWords => Of.SelfWords;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => "create a token copy";

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override EffectDef? WithFixedTokenCount(QuantityDef.Fixed count, Seq<Targeting.TargetSpec> targets) =>
            TokenCopyPhrase.Accepts(new SpellDef(targets, this)) ? this with { Count = count } : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Count.SourceIn(writer) is { } count
            ? $"new EffectDef.CreateTokenCopies({Of.SourceIn(writer)}, {count}"
                + $"{(Except is null ? "" : $", {Except.SourceIn(writer)}")})"
                + Properties(writer)
            : null;

        private string Properties(DefinitionSourceWriter writer)
        {
            var properties = new List<string>(2);
            if (EntersTapped) properties.Add("EntersTapped = true");
            if (Creator is not null) properties.Add($"Creator = {Creator.SourceIn(writer)}");
            if (Fate is not null) properties.Add($"Fate = {Fate.Source}");
            return properties.Count == 0 ? "" : $" {{ {string.Join(", ", properties)} }}";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Of.Resolve(context) is not { } resolved) return;
            var (original, referred) = resolved;
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            if (Creator is null or { Kind: CopyCreatorKind.You })
            {
                var created = await TokenFactory.CreateCopiesAsync(original, context.Controller, context.Resolution,
                    count: count, except: Except?.ToExceptions(), entersTapped: EntersTapped, sourceObject: referred).ConfigureAwait(false);
                if (Fate is { } fate && created.Count > 0)
                    fate.Schedule(context.Resolution, context.SourceCard
                        ?? throw new InvalidOperationException("A delayed token instruction requires its creating source."),
                        About.Objects(created.Select(static token => new TriggeringObject(token, token.Ref))));
                return;
            }

            var controller = referred is { } named ? ObjectViews.BattlefieldController(original, named) : original.Controller;
            await TokenFactory.CreateCopiesForPlayersAsync(CopyEffects.CopiableValuesOf(original, Except?.ToExceptions(), referred),
                Creator.Resolve(context, controller), count, context.Resolution).ConfigureAwait(false);
        }

        internal ValueTask Create(EffectContext context, CopyEffects.Snapshot copied, Player? originalController)
        {
            var count = Count.Evaluate(context);
            return TokenFactory.CreateCopiesForPlayersAsync(copied,
                Creator?.Resolve(context, originalController) ?? [context.Controller], count, context.Resolution);
        }
    }
}
