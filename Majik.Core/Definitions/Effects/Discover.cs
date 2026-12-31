using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.57, 608.2c. The controller discovers the given amount, then the
    /// follow-up instruction can read that discovery's result.</summary>
    [method: DefinitionConstructor]
    public sealed record Discover(QuantityDef Amount) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        public QuantityDef Amount { get; } = CheckAmount(Amount);

        private readonly EffectDef? _then;

        internal EffectDef? Then
        {
            get => _then;
            init => _then = value ?? throw new ArgumentNullException("then");
        }

        internal Discover(QuantityDef amount, EffectDef then) : this(amount) => Then = then;

        private static QuantityDef CheckAmount(QuantityDef amount)
        {
            ArgumentNullException.ThrowIfNull(amount);
            if (amount.Printed is < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            return amount;
        }

        internal override BotIntent Intent => BotIntent.CardAdvantage | (Then?.Intent ?? BotIntent.None);

        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX || Then?.ReadsAnnouncedX == true;

        internal override bool ReadsCastSpellPower => Then?.ReadsCastSpellPower == true;

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then?.CausesWatchedAction(trigger) == true;

        internal override bool ContainsModalChoice => Then?.ContainsModalChoice == true;

        internal override IEnumerable<LinkDef> Links => Then?.Links ?? [];

        internal override string? SelfWords => Then?.SelfWords;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then?.CardsTakenFromLibrary(probe, player) ?? 0;

        public override bool TakesLife() => Then?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, Then?.LifeChange(probe, player) ?? 0);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Amount.SourceIn(writer) is not { } amount) return null;
            if (Then is null) return $"new EffectDef.Discover({amount})";
            return Then.SourceIn(writer) is { } then ? $"new EffectDef.Discover({amount},\n                {then})" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var result = await DiscoverAction.RunAsync(context.Resolution, player, Amount.Evaluate(context))
                .ConfigureAwait(false);
            if (Then is not null && !player.HasLost)
                await Then.Resolve(context.WithDiscoveredManaValue(result.DiscoveredManaValue(context.Resolution)))
                    .ConfigureAwait(false);
        }
    }
}
