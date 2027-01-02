using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The printed reference to the entrant of a creation instruction (CR 608.2c).</summary>
public enum CreatedTokenHasteReference { It, ThatToken, They }

public sealed record CreatedTokenHaste(CreatedTokenHasteReference Reference, bool UntilEndOfTurn) : IDefinitionData;

/// <summary>Alternate placements of the instruction to enter attacking (CR 508.4).</summary>
public enum TokenAttackWording { AfterToken, NamedEntrantSentence }

/// <summary>The creator named in the instruction (CR 111.2, 608.2h).</summary>
public enum TokenCreator { Implicit, You, ItsController }

/// <summary>Printed placement of a resolution-time token count (CR 608.2h).</summary>
internal enum CountedTokenWording { ForEachBefore, ForEachAfter, EqualTo }
internal enum TokenBatchLabel { Domain, Converge }

/// <summary>The position of the counted opponents and the printed subject of the creation (CR 109.5, 608.2h).</summary>
public enum OpponentTokenWording { BeforeCreation, BeforeYouCreate, AfterCreation, AfterCreationYouHave }

public abstract partial record EffectDef
{
    /// <summary>"Create [a number of] [power]/[toughness] [colours] [subtypes] [artifact or enchantment] creature tokens
    /// with [keywords]" (CR 111.2, 111.4, 701.7a). No colour is colourless and several
    /// are multicoloured (CR 105.2b, 105.2c). <see cref="Abilities"/> is the ability the tokens are created with, printed in
    /// quotes: part of their copiable values (CR 111.3, 707.2).</summary>
    public sealed record CreateCreatureTokens(
        QuantityDef Count, int Power, int Toughness, Seq<ManaColor> Colors, Seq<CardSubtype> Subtypes, Seq<string> Keywords)
        : EffectDef
    {
        internal override bool IsTargetPlayerTokenInstruction => TargetCreator is { Slot: 0 }
            && CreatureTokenEffectFamily.CanWrite(this);

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(false, 0, side, 0);

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override void ProjectDepartureWorth(ref DepartureWatchValue worth, in DepartureForecast departure) =>
            worth.Benefit(departure.Watcher, departure.Frame.If is not null && Count is QuantityDef.Fixed count && BodySize is null
                ? TokenTriggerValue.CountedPoints(this, departure.Watcher, count.Value, departure.Leaving) : 2);

        internal override string? RenderParleyReward(IRenderer renderer) =>
            ParleyRow.TokenWords(this with { Count = QuantityDef.Of(1) }, renderer);

        internal override double SurvivingSourceDamageReward(Player controller) => Count is QuantityDef.Fixed count
            && BodySize is null ? Players.Agents.BriefTokenPolicy.FiringWorth(this, controller, count.Value, Power, Toughness) : 0;

        internal override bool HasChapterGame => CreatureTokenEffectFamily.IsFixedWithOptionalFlying(this)
            || CreatureTokenEffectFamily.IsOpponentBatch(this);

        internal override bool CanRepeatForAttackers => TargetCreator is null && CreatureTokenEffectFamily.IsFixedSingle(this);

        internal override int RepeatedAttackRewardValue => 2;

        internal override int SelfAttackBatchValue(Permanent source, Player controller) =>
            CreatureTokenEffectFamily.CountsNonFaerieAttackers(this) ? 0
                : (int)TokenTriggerValue.CountedPoints(this, controller, AmountForecast.For(Count, controller, source: source) ?? 0);

        internal override TokenCreationPart? CreationPart(Func<QuantityDef, int> evaluate)
        {
            if (Attachment is not null || TargetCreator is not null) return null;
            var count = evaluate(Count);
            return count > 0
                ? new(TokenSpec(BodySize is { } size ? evaluate(size) : null), count, EntersTapped)
                : null;
        }

        internal override bool ReadsAnnouncedX => Count is QuantityDef.X || BodySize is QuantityDef.X;

        internal override bool IsVariableTokenBatch => TargetCreator is null && OpponentWording is null && !EachPlayer && !TappedAndAttacking
            && TokenBatchCount.IsVariable(Count);

        internal override QuantityDef? TargetTokenQuantity => Count.ReadsTargetSlot ? Count : null;

        internal override EffectDef WithResolvedTokenCount(int value) => this with { Count = QuantityDef.Of(value) };

        internal override double ProjectTokenBatch(Players.Player creator, int value, Permanent? leaving) =>
            Players.Agents.TokenTriggerValue.CountedPoints(this, creator, value, leaving);

        internal override bool OnlyMakesAnnouncedTokens => Count is QuantityDef.X;

        internal override EffectDef? WithFixedTokenCount(QuantityDef.Fixed count, Seq<TargetSpec> targets)
        {
            var replacement = this with { Count = count };
            return Count is QuantityDef.Fixed && CreatureTokenEffectFamily.CanWrite(replacement) ? replacement : null;
        }

        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Count is QuantityDef.X ? Count.AboveZero : HasInstructionValue
                ? probe => AmountForecast.TokenBatchMightMakeTokens(Count, probe) : null;

        internal override bool HasInstructionValue => IsVariableTokenBatch && Count is not QuantityDef.X && BodySize is null;

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue && AmountForecast.ForTokenBatch(Count, game.Self, source, givesUp) is { } count
                ? (int)TokenTriggerValue.CountedPoints(this, game.Self, count) : 0;

        internal override ValueTask CreateForAttackers(ResolutionContext resolution, IEnumerable<Player> creators) =>
            TokenFactory.CreateForPlayersAsync(TokenSpec(), creators, 1, resolution);

        internal override TriggerOffer EventAmountNeeds =>
            (Count.EventAmountOffer | (BodySize?.EventAmountOffer ?? TriggerOffer.None)) is var offer
                && offer != TriggerOffer.None ? TriggerOffer.NewToken | offer : TriggerOffer.None;

        internal override string? EventAmountWords => Count is QuantityDef.TriggeringEventAmount
            ? new CreatureTokenEffectFamily().Render(this, Grammar.Engine.Start()) : null;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            TargetCreator is not null ? (view.Recipients(this) ?? 0) * Math.Max(1, (Power + (double)Toughness) / 4)
            : OpponentMultiplier is not null || Count is QuantityDef.X or QuantityDef.OpponentsAttackedThisTurn
                ? view.TokenCount(Count)
                : HasInstructionValue ? view.CountedCreatureTokens(this)
                : Count is QuantityDef.Fixed amount && BodySize is null
                    ? amount.Value * Math.Max(1, (Power + (double)Toughness) / 4) : 1;

        internal override double? KickedEntryWorth(Game.GameContext game, Permanent entrant) =>
            this is { Count: QuantityDef.Fixed count, Keywords.Count: > 0, BodySize: null, Fate: null } && Named is null
                ? count.Value * Math.Max(0, Power + Toughness) / 5.0 : null;

        internal override double OpenHitReward => this is
            { Count: QuantityDef.Fixed count, BodySize: null, EachPlayer: false, Fate: null, Abilities.Count: 0 }
            ? count.Value * (1d + (Power + (double)Toughness) / 2) : 0;

        /// <summary>The triggering creature's controller decides whether to create the batch (CR 603.5, 608.2h, 111.2).</summary>
        public bool MayByTriggeringController { get; init; }

        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            var points = (int)(2 * OpenHitReward);
            if (!MayByTriggeringController) return worth.ForController(points);
            if (worth.AttackerController is not { } creator) return 0;
            return CardData.ContextOpponents.AreOpposed(worth.Actor, creator) ? -points : points;
        }

        internal int? OpponentMultiplier => Count.OpponentMultiplier;

        private readonly Seq<FrameDef> _abilities;

        /// <summary>Tokens of one colour.</summary>
        public CreateCreatureTokens(QuantityDef count, int power, int toughness, ManaColor color,
            Seq<CardSubtype> subtypes, Seq<string> keywords)
            : this(count, power, toughness, Seq.Of(color), subtypes, keywords)
        {
        }

        /// <summary>The common power and toughness determined as the tokens are created (CR 111.3, 608.2h).</summary>
        public QuantityDef? BodySize { get; init; }

        /// <summary>One delayed instruction for the entire batch as it actually entered (CR 603.7c).</summary>
        public TokenFate? Fate { get; init; }

        /// <summary>The card types the tokens have beside creature (CR 111.4).</summary>
        public Seq<CardType> ExtraTypes { get; init; }

        /// <summary>The printed name, when given. Otherwise the factory names the token for its subtypes (CR 111.4).</summary>
        public string? Named { get; init; }

        /// <summary>The token is created with the legendary supertype (CR 205.4d).</summary>
        public bool Legendary { get; init; }

        /// <summary>A subsequent instruction grants haste only to the created objects (CR 611.2c, 702.10).</summary>
        public CreatedTokenHaste? GrantedHaste { get; init; }

        /// <summary>CR 301.5c, 701.3. A move of the source Equipment to one of this batch's actual entrants.</summary>
        internal AttachSource? Attachment
        {
            get;
            init => field = value is null or { Bearer: Affected.CreatedToken } ? value
                : throw new ArgumentException("A creation attaches its source only to a token it created.", nameof(Attachment));
        }

        internal override string? SelfWords => Attachment?.SelfWords;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Attachment?.CardsTakenFromLibrary(probe, player) ?? 0;

        public override bool TakesLife() => Attachment?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) => Attachment?.LifeChange(probe, player) ?? 0;

        /// <summary>Printed wording when the creator makes tokens for each opponent (CR 111.2, 608.2h).</summary>
        public OpponentTokenWording? OpponentWording { get; init; }

        internal CountedTokenWording? CountWording { get; init; }
        internal TokenBatchLabel? CountLabel { get; init; }

        internal override Payments.PaymentPreference? PaymentWish => Count.PaymentWish;

        /// <summary>The tokens enter tapped and attacking (CR 110.5b, 508.4).</summary>
        public bool TappedAndAttacking { get; init; }

        public TokenAttackWording? AttackWording { get; init; }

        /// <summary>The tokens enter tapped without joining combat (CR 110.5b).</summary>
        public bool EntersTapped { get; init; }

        /// <summary>Each player creates the stated batch simultaneously (CR 101.4, 111.2, 701.7a).</summary>
        public bool EachPlayer { get; init; }

        public TokenCreator Creator { get; init; }

        /// <summary>The still-legal player in this slot creates and owns the batch (CR 111.2, 608.2b).</summary>
        public Affected.Target? TargetCreator { get; init; }

        public override RecipientChange? DescribeRecipientChange() => TargetCreator is { } target
            ? new(target, Helps: true, Temporary: false) : null;

        /// <summary>The tokens are created with the static restriction "This token can't block" (CR 111.3, 509.1b).</summary>
        public bool CannotBlock { get; init; }

        /// <summary>A numbered keyword the token is created with, separate from the text in its quote (CR 111.3).</summary>
        public AbilityDef.Keyword? NumberedKeyword { get; init; }

        /// <summary>The token's own quoted text. It reads and writes no link (CR 607.2d) and each token binds
        /// its own runtime abilities.</summary>
        public Seq<FrameDef> Abilities
        {
            get => _abilities;
            init => _abilities = value.Count == 0 || value is [TriggeredAbilityDef or ActivatedAbilityDef or QuotedAbilityDef { CanBind: true }] && !value[0].Reads.Any()
                && value[0].Sets is null
                // CR 201.5a: a resolving effect gives a token no granter to name.
                && value[0] is not TriggeredAbilityDef { NamesGranter: true }
                    ? value
                    : throw new ArgumentException("A token is created with at most one triggered or activated ability without links or a granter.",
                        nameof(value));
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (!(CreatureTokenEffectFamily.CanWrite(this) || TappedTokenAfterTargetRow.IsTappedToken(this))
                || Count.SourceIn(writer) is not { } count) return null;
            var colors = Colors switch
            {
                [var one] => $"ManaColor.{one}",
                [] => "Seq<ManaColor>.Empty",
                _ => $"Seq.Of({string.Join(", ", Colors.Select(color => $"ManaColor.{color}"))})",
            };
            var keywords = Keywords.Count == 0 ? "default"
                : $"Seq.Of({string.Join(", ", Keywords.Select(DefinitionLiterals.Literal))})";
            var properties = new List<string>();
            if (ExtraTypes.Count > 0)
                properties.Add($"ExtraTypes = Seq.Of({string.Join(", ", ExtraTypes.Select(type => $"CardType.{type}"))})");
            if (BodySize is { } body)
            {
                if (body.SourceIn(writer) is not { } size) return null;
                properties.Add($"BodySize = {size}");
            }
            if (Fate is { } fate) properties.Add($"Fate = {fate.Source}");
            if (Named is { } named) properties.Add($"Named = {DefinitionLiterals.Literal(named)}");
            if (Legendary) properties.Add("Legendary = true");
            if (GrantedHaste is { } haste)
                properties.Add($"GrantedHaste = new CreatedTokenHaste(CreatedTokenHasteReference.{haste.Reference}, {(haste.UntilEndOfTurn ? "true" : "false")})");
            if (Attachment is { } attach)
            {
                if (attach.SourceIn(writer) is not { } movement) return null;
                properties.Add($"Attachment = {movement}");
            }
            if (OpponentWording is { } wording) properties.Add($"OpponentWording = OpponentTokenWording.{wording}");
            if (CountWording is { } placement) properties.Add($"CountWording = CountedTokenWording.{placement}");
            if (CountLabel is { } label) properties.Add($"CountLabel = TokenBatchLabel.{label}");
            if (TappedAndAttacking) properties.Add("TappedAndAttacking = true");
            if (AttackWording is { } attack) properties.Add($"AttackWording = TokenAttackWording.{attack}");
            if (EntersTapped) properties.Add("EntersTapped = true");
            if (EachPlayer) properties.Add("EachPlayer = true");
            if (Creator != TokenCreator.Implicit) properties.Add($"Creator = TokenCreator.{Creator}");
            if (TargetCreator is { } target) properties.Add($"TargetCreator = {target.SourceIn(writer)}");
            if (MayByTriggeringController) properties.Add("MayByTriggeringController = true");
            if (CannotBlock) properties.Add("CannotBlock = true");
            if (NumberedKeyword is { } keyword)
            {
                if (keyword is not { Value: { } value, Name: ToxicFamily.Keyword }) return null;
                properties.Add(writer.Using("Majik.Core.CardText",
                    $"NumberedKeyword = new AbilityDef.Keyword(ToxicFamily.Keyword) {{ Value = {DefinitionLiterals.Number(value)} }}"));
            }
            if (Abilities.Count != 0)
            {
                // An ability that has no spelling leaves the token unwritten, never written without it.
                var ability = Abilities[0].TokenAbilitySourceIn(writer);
                if (ability is null) return null;
                properties.Add($"Abilities = Seq.Of<FrameDef>({ability})");
            }
            var abilities = properties.Count == 0 ? "" : $"\n            {{ {string.Join(", ", properties)} }}";
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.CreateCreatureTokens({count}, {DefinitionLiterals.Number(Power)}, {DefinitionLiterals.Number(Toughness)}, "
                + $"{colors}, Seq.Of({string.Join(", ", Subtypes.Select(type => $"CardSubtype.{type}"))}), {keywords}){abilities}";
        }

        internal override BotIntent Intent => TargetCreator is not null ? base.Intent | BotIntent.BenefitsTarget
            : Attachment is not null || Abilities is [QuotedAbilityDef] ? BotIntent.Token : base.Intent;

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Attachment is not null ? "create the creature token and attach the Equipment"
                : Count is QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived }
                ? "create that many creature tokens"
                : Abilities is [QuotedAbilityDef] ? "create the creature tokens"
                : Count is QuantityDef.Fixed { Value: > 0 and <= 10 } && CreatureTokenEffectFamily.CanWrite(this)
                    ? new CreatureTokenEffectFamily().Render(this, Grammar.Engine.Start()) : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            var creator = Creator == TokenCreator.ItsController ? context.Resolution.TriggeringObjectController : context.Controller;
            if (creator is null || creator.HasLost) return;
            // CR 111.3, 707.2: the determined size is in the copiable token spec. Zero is an actual body.
            var spec = TokenSpec(BodySize?.Evaluate(context));
            if (TargetCreator is { } target)
            {
                if (context.Target(target.Slot) is Player { IsInGame: true } player)
                    await TokenFactory.CreateOnBattlefieldAsync(spec, player, count, context.Resolution.ForTargetlessPlayer(player))
                        .ConfigureAwait(false);
                return;
            }
            if (MayByTriggeringController)
            {
                var resolution = context.Resolution;
                if (resolution.TriggeringObjectController is not { IsInGame: true } chooser) return;
                var question = new YesNo(chooser, new DecisionContext(DecisionReason.May,
                    $"Create {new CreatureTokenEffectFamily().Render(this, Grammar.Engine.Start())[CreatureTokenEffectFamily.ControllerMayCreate.Length..]}?")
                {
                    View = resolution.Game?.AsSeenBy(chooser),
                    Source = context.SourceCard,
                    Intent = BotIntent.Token,
                });
                if (await resolution.Decisions.Ask(question, resolution.Ct).ConfigureAwait(false))
                    await TokenFactory.CreateOnBattlefieldAsync(spec, chooser, count, resolution, EntersTapped).ConfigureAwait(false);
                return;
            }
            if (TappedAndAttacking)
            {
                var arrived = await EntersAttacking.CreateTokenEntrantsAsync(context.Resolution, context.Controller, spec, count)
                    .ConfigureAwait(false);
                if (Fate is not null || arrived.Count > 0 && GrantedHaste is not null) FinishEntrants(context, arrived);
                return;
            }
            if (GrantedHaste is not null || Fate is not null || Attachment is not null)
            {
                var batch = EachPlayer
                    ? await TokenFactory.CreateForPlayersAsync(spec, Primitives.EachPlayer.Of(context.Resolution, [context.Controller])
                        .ToDictionary(player => player, _ => count), context.Resolution).ConfigureAwait(false)
                    : await TokenFactory.CreateEntrantsAsync(spec, context.Controller, count, context.Resolution, EntersTapped)
                        .ConfigureAwait(false);
                FinishEntrants(context, batch.Entrants);
                if (Attachment is { } move)
                    await move.AttachToCreatedToken(context, batch.Entrants).ConfigureAwait(false);
                return;
            }

            if (!EachPlayer)
            {
                await TokenFactory.CreateOnBattlefieldAsync(spec, creator, count, context.Resolution, EntersTapped)
                    .ConfigureAwait(false);
                return;
            }

            await TokenFactory.CreateForPlayersAsync(spec, context.Controller, count, context.Resolution).ConfigureAwait(false);
        }

        // CR 400.7, 614.6: both instructions use the exact committed objects, including replacement entrants.
        private void FinishEntrants(EffectContext context, IReadOnlyList<TokenFactory.TokenEntrant> entrants)
        {
            if (GrantedHaste is { } haste && entrants.Count > 0)
            {
                using var change = Fx.ChangeTogether(context.Controller);
                for (var i = 0; i < entrants.Count; i++)
                {
                    var (card, reference) = entrants[i];
                    if (card is { IsPresentOnBattlefield: true, ActiveEffects: { } effects }
                        && TrackedObject.StillNames(card, reference))
                    {
                        if (haste.UntilEndOfTurn) GrantKeywords.GrantTo(card, "Haste");
                        else effects.Register(AbilityEffects.Grant(card, "Haste"));
                    }
                }
            }

            if (Fate is { } fate && context.Controller.IsInGame)
                fate.Schedule(context.Resolution, context.SourceCard
                    ?? throw new InvalidOperationException("A delayed token instruction requires its creating source."),
                    TokenFactory.AboutEntrants(entrants));
        }

        internal TokenFactory.TokenSpec TokenSpec(int? size = null)
        {
            var keywords = CannotBlock ? Seq.Of([.. Keywords, CombatAbilities.CantBlock]) : Keywords;
            return CreatureTokenSpec(size ?? Power, size ?? Toughness, Colors, Subtypes, keywords, TokenAbilities(), ExtraTypes,
                Named, Legendary);
        }

        // Null without allocating for a plain token: the closures are in a method of their own.
        private Func<Permanent, Players.Player, IEnumerable<IAbility>>? TokenAbilities() =>
            Abilities is [var frame] ? BuilderOf(frame, Subtypes, NumberedKeyword)
                : NumberedKeyword is { } numbered ? NumberedAbility(numbered) : null;

        private static Func<Permanent, Players.Player, IEnumerable<IAbility>> NumberedAbility(AbilityDef.Keyword numbered) =>
            (token, controller) => [new KeywordAbility(numbered.Name, token, controller, arg: numbered.Value)];

        // CR 707.2. The function closes over the definitions and the printed line only: the token keeps it, and a copy of the
        // game shares it.
        private static Func<Permanent, Players.Player, IEnumerable<IAbility>> BuilderOf(
            FrameDef frame, Seq<CardSubtype> subtypes, AbilityDef.Keyword? numbered)
        {
            if (frame is TriggeredAbilityDef trigger)
                return (token, controller) => [trigger.Build(token, controller)];
            if (frame is QuotedAbilityDef quote)
            {
                var printed = quote.ActivationText();
                return numbered is null ? (token, controller) => quote.Bind(token, controller, printed)
                    : (token, controller) => quote.Bind(token, controller, printed)
                        .Prepend(new KeywordAbility(numbered.Name, token, controller, arg: numbered.Value));
            }
            var activation = (ActivatedAbilityDef)frame;
            var line = QuotedAbility.Render(activation, subtypes);
            return (token, controller) => [activation.Bind(token, controller, line)];
        }
    }

    private static TokenFactory.TokenSpec CreatureTokenSpec(int power, int toughness, Seq<ManaColor> colors,
        Seq<CardSubtype> subtypes, Seq<string> keywords = default,
        Func<Permanent, Players.Player, IEnumerable<IAbility>>? abilities = null, Seq<CardType> extraTypes = default,
        string? named = null, bool legendary = false)
    {
        return new TokenFactory.TokenSpec(power, toughness, [.. subtypes], [.. keywords],
            colors.Count == 1 ? [colors[0]] : [.. colors],
            ExtraTypes: extraTypes.Count == 0 ? null : [.. extraTypes], Abilities: abilities,
            Named: named, Supertypes: legendary ? [CardSupertype.Legendary] : null);
    }

    /// <summary>"Return target creature card ... from your graveyard to the battlefield" (CR 400.7,
    /// 603.6a): the target is read again as it resolves (CR 608.2b), and enters on the awaited move.</summary>
    public sealed record ReturnToBattlefield(Affected Who) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff;

        internal override ValueTask Resolve(EffectContext context) =>
            Return(context, Who.Resolve(context), new ReturnTo.Battlefield());
    }

    /// <summary>"If it's the first combat phase of your turn, there is an additional combat phase after
    /// this phase" (CR 500.8, 506.1).</summary>
    public sealed record AdditionalCombatIfFirst : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            var services = ResolvingGame.Services(context.Resolution) ?? context.Controller.Game?.Services;
            if (services is { TurnState.CombatPhasesThisTurn: 1 }
                && ReferenceEquals(services.Effects.ActivePlayer, context.Controller))
                AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return ValueTask.CompletedTask;
        }
    }
}
