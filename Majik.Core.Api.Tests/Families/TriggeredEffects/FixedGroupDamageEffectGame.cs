using Majik.Core.Abilities;
using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal class FixedGroupDamageEffectGame : TriggeredEffectGame
{
    private sealed record Witness(Player Controller, Func<Permanent?> Source, List<DamageDealtEvent> Receipts,
        List<CreatureAttacksEvent> Attacks, List<CombatDamageDealtEvent> Combat)
    {
        public required FixedGroupDamageWords Printed { get; set; }
        public object[] Recipients { get; set; } = [];
        public DamageSourceInfo? DamageSource { get; set; }
        public int Before { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, Witness> _games = [];
    private readonly ConditionalWeakTable<Permanent, Witness> _changed = [];

    internal override string Id => "fixed-group-damage";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "it deals 2 damage to each creature and each player");

    internal override TriggeredWords? Read(string trigger, string effect) => FixedGroupDamageWords.Read(effect) is { } read
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = read.Optional }
        : null;

    /// <summary>The sentence of <paramref name="words"/> that deals the damage.</summary>
    private protected virtual string DamageSentence(string words) => words;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var read = FixedGroupDamageWords.Read(DamageSentence(words.OwnWords!))!;
        read.Arrange(game, you);
        _games.AddOrUpdate(game, new(you, source, game.Record<DamageDealtEvent>(), game.Record<CreatureAttacksEvent>(),
            game.Record<CombatDamageDealtEvent>()) { Printed = read });
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var witness = _games.GetValue(game, _ => throw new InvalidOperationException("The damage game was not arranged."));
        var source = witness.Source();
        var firing = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().FirstOrDefault(ability => source is not null && ability.Source == source);
        witness.DamageSource = source is null ? null
            : firing?.SourceObject is { } original ? DamageSourceInfo.Of(source, original)
            : DamageSourceInfo.Of(source);
        // CR 508.5, 510.2: who was attacked, and who was dealt the combat damage.
        if (witness.Printed.NamesDefendingPlayer)
            witness.Printed = witness.Printed with { Named = witness.Attacks.Last(attack => attack.Attacker == source).DefendingPlayer };
        if (witness.Printed.NamesThatPlayer)
            witness.Printed = witness.Printed with { Named = witness.Combat.Last(hit => hit.Source == source && hit.TargetPlayer is not null).TargetPlayer };
        witness.Recipients = witness.Printed.Recipients(game, witness.Controller, source, witness.DamageSource);
        witness.Before = witness.Receipts.Count;
        foreach (var card in witness.Recipients.OfType<Permanent>())
        {
            _changed.AddOrUpdate(card, witness);
            // CR 704.5m, 704.5n: what is attached to a creature that dies of it does not stay as it was.
            if (card.IsEffectivelyCreature() && witness.Printed.Amount >= card.GetEffectiveToughness())
                foreach (var attached in card.Attachments.OfType<Permanent>()) _changed.AddOrUpdate(attached, witness);
        }
    }

    internal override bool ChangesUnnamed(Permanent permanent) => _changed.TryGetValue(permanent, out _);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var witness = _games.GetValue(game, _ => throw new InvalidOperationException("The damage game was not arranged."));
        var source = witness.Source();
        var hits = witness.Receipts.Skip(witness.Before)
            // A card that was cycled is no permanent: its words' hits are every noncombat hit,
            // and an instant or sorcery card's are labelled as a spell's (DamageFunnel).
            .Where(hit => source is null
                ? hit.DamageType != DamageType.Combat
                : hit.DamageType == DamageType.Ability && hit.SourceCard == source).ToArray();
        witness.Printed.Check(hits, firings, witness.Recipients);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            var loss = hits.Where(hit => hit.TargetPlayer == seat).Sum(hit => hit.Amount);
            var gain = witness.DamageSource is { Lifelink: true, Controller: var controller } && controller == seat
                ? hits.Sum(hit => hit.Amount) : 0;
            Assert.Equal(was[i].Life - loss + gain, now[i].Life);
            Assert.Equal(was[i].Hand.Count, now[i].Hand.Count);
        }
    }
}
