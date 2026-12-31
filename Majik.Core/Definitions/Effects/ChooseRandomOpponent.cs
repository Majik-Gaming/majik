using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>Which opponents a random choice takes its candidates from, as the instruction resolves.</summary>
public abstract record OpponentFilterDef : IDefinitionData
{
    internal OpponentFilterDef() { }

    internal abstract bool Allows(EffectContext context, Player opponent);

    /// <summary>This as C#, for a generated definition (#6076); null when it has no spelling there.</summary>
    internal virtual string? SourceIn(DefinitionSourceWriter writer) => null;
}

/// <summary>"That this creature didn't attack during your last combat": the opponents the ability's source, the object it
/// was (CR 400.7), was not declared attacking in the last finished combat phase of the ability's controller (CR 506.1,
/// 508.1b). A creature that attacked nobody then, or was not theirs, allows every opponent.</summary>
public sealed record ThisCreatureDidNotAttackInYourLastCombat : OpponentFilterDef
{
    internal override bool Allows(EffectContext context, Player opponent) =>
        (context.Resolution.SourceObject ?? context.Source?.Ref) is not { } creature
        || !opponent.Game!.AttackedInLastCombatOf(context.Controller, creature, opponent);

    internal override string? SourceIn(DefinitionSourceWriter writer) => "new ThisCreatureDidNotAttackInYourLastCombat()";
}

public abstract partial record EffectDef
{
    /// <summary>"Choose an opponent at random", and what the words after it do with "that player". The candidates are the
    /// controller's opponents still in the game (CR 102.2, 800.4a) that <see cref="Among"/> allows, in seat order. The
    /// choice is made as this resolves (CR 608.2d) from the game's public random stream, with exactly one draw for two or
    /// more candidates and none for one or none: that fixes the sequence a seed gives. The draw is made only here, so an
    /// offer, a preview or an evaluation never moves it. With no candidate, only <see cref="Otherwise"/> runs.</summary>
    public sealed record ChooseRandomOpponent : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None);

        public ChooseRandomOpponent(EffectDef then)
        {
            ArgumentNullException.ThrowIfNull(then);
            Then = then;
        }

        public EffectDef Then { get; }

        public OpponentFilterDef? Among { get; init; }

        public EffectDef? Otherwise { get; init; }

        private IEnumerable<EffectDef> Branches => Otherwise is null ? [Then] : [Then, Otherwise];

        internal override string? SelfWords => Branches.Select(step => step.SelfWords).FirstOrDefault(words => words is not null);

        internal override IEnumerable<LinkDef> Links => Branches.SelectMany(step => step.Links);

        internal override Cards.BotIntent Intent => Branches.Aggregate(Cards.BotIntent.None, (all, step) => all | step.Intent);

        internal override bool ReadsAnnouncedX => Branches.Any(step => step.ReadsAnnouncedX);

        internal override bool ReadsCastSpellPower => Branches.Any(step => step.ReadsCastSpellPower);

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Branches.Any(step => step.CausesWatchedAction(trigger));

        internal override bool ContainsModalChoice => Branches.Any(step => step.ContainsModalChoice);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Branches.Max(step => step.CardsTakenFromLibrary(probe, player));

        public override bool TakesLife() => Branches.Any(step => step.TakesLife());

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Branches.Min(step => step.LifeChange(probe, player));

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var then = Then.SourceIn(writer);
            var among = Among?.SourceIn(writer);
            var otherwise = Otherwise?.SourceIn(writer);
            if (then is null || Among is not null && among is null || Otherwise is not null && otherwise is null) return null;

            var rest = new[] { among is null ? null : $"Among = {among}", otherwise is null ? null : $"Otherwise = {otherwise}" }
                .OfType<string>().ToArray();
            var call = $"new EffectDef.ChooseRandomOpponent({then})";
            return rest.Length == 0 ? call : $"{call} {{ {string.Join(", ", rest)} }}";
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            // CR 120.8: an instruction that only deals zero damage needs no recipient. These amounts
            // are independent of the recipient, so read them once before consulting public randomness.
            var directDamage = Otherwise is null && Then is DealDamage
            {
                Recipient: Affected.ChosenPlayer, Players: DamagedPlayers.None, Dealer: null,
                Amount: QuantityDef.Fixed or QuantityDef.RevealedTopMaxManaValue,
            } damage ? damage : null;
            var amount = directDamage?.Amount.Evaluate(context) ?? 0;
            if (directDamage is not null && amount <= 0) return ValueTask.CompletedTask;

            var controller = context.Controller;
            var game = controller.Game!;
            var candidates = game.PlayersAsSetUp
                .Where(player => player.IsInGame && game.AreOpponents(controller.Id, player.Id)
                    && (Among?.Allows(context, player) ?? true))
                .ToList();
            if (candidates.Count == 0) return Otherwise?.Resolve(context) ?? ValueTask.CompletedTask;

            var at = candidates.Count == 1 ? 0 : Random.GameRandomRegistry.ForPublic(controller).Next(candidates.Count);
            var chosen = context.WithChosenPlayer(candidates[at]);
            return directDamage?.Resolve(chosen, amount) ?? Then.Resolve(chosen);
        }
    }
}
