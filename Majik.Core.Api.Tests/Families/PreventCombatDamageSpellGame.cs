using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays both matching and outside damage through the funnel (CR 615.1, 615.6).</summary>
internal sealed class PreventCombatDamageSpellGame : BoardSpellGame
{
    internal override string Row => "prevent-combat-damage";
    internal override string Words => "prevent all combat damage that would be dealt this turn";
    internal override IEnumerable<string> OtherWords =>
        ["prevent all damage that would be dealt", "prevent all damage that would be dealt to you next turn"];
    internal override bool TargetsAnOpponent(string words) =>
        words.Contains("target opponent", StringComparison.Ordinal);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeDamage(game, casters, foe, words);

    internal static Board ArrangeDamage(TestGame game, IReadOnlyList<Player> casters, Player foe, string words,
        Permanent? self = null, Func<bool>? resolved = null, Func<Permanent?>? liveSource = null,
        bool preview = false, IReadOnlyCollection<Permanent>? combatants = null)
    {
        var me = casters[0];
        var grammar = Grammar.Engine.Start();
        var text = char.ToLowerInvariant(words[0]) + words[1..];
        var reading = DamageMatchPhrase.Read(new Phrase(text, Referent: self is null && liveSource is null ? Referent.None : Referent.Source), grammar)
            ?? throw new InvalidOperationException(words);
        var match = reading.Match;
        var creatures = new List<Permanent>();
        foreach (var player in game.Players)
        {
            player.SetLifeTotal(100);
            foreach (var name in new[] { "Wall of Stone", "Hill Giant", "Rumbling Baloth", "Wind Drake", "Stampeding Rhino",
                "Drudge Skeletons", "Devoted Retainer", "Myr Enforcer", "Colossal Dreadmaw", "Merfolk Looter",
                "Alpine Watchdog" })
                creatures.Add((Permanent)Put(game, player, name));
            if (words.Contains("target legendary creature", StringComparison.Ordinal))
                creatures.Add((Permanent)Put(game, player, "Isamaru, Hound of Konda"));
        }
        if (self?.IsEffectivelyCreature() == true) creatures.Add(self);
        if (combatants is not null) creatures.AddRange(combatants);
        else if (words.Contains("attacking", StringComparison.Ordinal)
            || words.Contains("blocked creature", StringComparison.Ordinal))
        {
            var attack = creatures.Where(c => c.Controller == foe && c.Name is "Hill Giant" or "Wind Drake").ToArray();
            LiveAttack.Declare(foe, me, attack);
            LiveAttack.Block(creatures.First(c => c.Controller == me && c.Name == "Wall of Stone"), attack[0]);
        }
        if (words.Contains("target tapped", StringComparison.Ordinal))
            foreach (var merfolk in creatures.Where(c => c.Name == "Merfolk Looter")) merfolk.Tap();
        var first = creatures.First(c => c.Controller == foe);
        CountersService.Add(first, CounterType.PlusOnePlusOne);
        var walker = game.Place(me, new Planeswalker("Defending walker", "", 20));
        var spellDamage = game.Record<DamageDealtEvent>();
        var spells = grammar.Targets.Any(spec => spec.Description.Contains("target spell", StringComparison.Ordinal))
            ? Enumerable.Range(0, 2).Select(_ => CannotBeCounteredGames.Cast(game, foe,
                game.Place(foe, "Shock", ZoneType.Hand), "R", me).GetAwaiter().GetResult()).ToArray()
            : [];
        var slots = grammar.Targets.Select(spec => new TargetSlot(
            Picks(spec).Take(spec.Description.StartsWith("X ", StringComparison.Ordinal) ? X : Math.Min(2, spec.Max)).ToArray(),
            null)).ToArray();
        var chosen = new Dictionary<Player, DamageSourceChoice>();
        if (match.From.Kind == DamageEndpointKind.ChosenSource)
        {
            foreach (var caster in casters.Distinct())
            {
                var source = creatures.First(c => match.From.Filter is not ObjectFilter.HasColor color || c.GetEffectiveColors().Contains(color.Color));
                chosen[caster] = new DamageSourceChoice(source, source.Ref, AsSpell: false);
                // Queue twice for a countered-then-recast board.
                game.Script(caster).QueueFromPile(source);
                game.Script(caster).QueueFromPile(source);
            }
        }

        var passed = new List<int>();
        var expected = new List<int>();
        return new(() => string.Join(',', passed), "")
        {
            Slots = slots,
            ExpectedAfterPayment = () => string.Join(',', expected),
            // CR 608.2c: the shield stands before a later instruction. Nothing is dealt here.
            AtDraw = () =>
            {
                using var scope = game.Game.EnterScope();
                var stopped = 0;
                foreach (var source in creatures.Where(c => c.IsPresentOnBattlefield))
                foreach (var combat in new[] { true, false })
                {
                    if (DamageFunnel.IntentFor(me, 1, source, combat) is not { } intent) continue;
                    var held = Stops(intent);
                    if ((game.Services.Replacements.PreviewDamageSequence(greatest: false)(intent)?.Amount ?? 0)
                        != (held ? 0 : 1)) return false;
                    if (held) stopped++;
                }
                return stopped > 0;
            },
            Then = () =>
            {
                using var scope = game.Game.EnterScope();
                passed.Clear();
                expected.Clear();
                var witnesses = creatures.Append(liveSource?.Invoke()).OfType<Permanent>()
                    .Where(c => c.IsPresentOnBattlefield).Distinct().ToArray();
                // The same names can appear on both sides. Keep each hit small, and use a distinct source and recipient
                // so a spell that preserves one direction still has a witness for the other.
                foreach (var creature in witnesses)
                {
                    Hit(creature, me, true);
                    Hit(creature, foe, false);
                    if (ReferenceEquals(creature, first)) Hit(creature, walker, true);
                }
                foreach (var creature in witnesses)
                {
                    Hit(ReferenceEquals(creature, first) ? creatures[1] : first, creature, true);
                    Hit(ReferenceEquals(creature, first) ? creatures[1] : first, creature, false);
                }
                foreach (var spell in spells)
                {
                    var stopped = resolved?.Invoke() != false
                        && Binding(match.From)?.Contains(EffectDef.PreventAllDamageThisTurn.DamageObjectOf(spell)) == true;
                    expected.Add(stopped ? 0 : 2);
                    passed.Add(spellDamage.Where(hit => ReferenceEquals(hit.SourceCard, spell.Card)).Sum(hit => hit.Amount));
                }
                return Task.CompletedTask;
            },
        };

        IEnumerable<object> Picks(TargetSpec spec) =>
            TargetEvaluator.Candidates(spec, game.Context(me), new TargetChooser(me, self, X: X))
                .Where(c => c is not Permanent permanent || creatures.Contains(permanent))
                .OrderBy(c => ReferenceEquals(c, foe) || c is Permanent permanent && permanent.Controller == foe ? 0 : 1)
                // The source last: aimed at it, its own lines would join the line under proof (CR 603.2, 608.2b).
                .ThenBy(c => ReferenceEquals(c, self) ? 1 : 0);

        void Hit(Permanent source, object recipient, bool combat)
        {
            if (DamageFunnel.IntentFor(recipient, 1, source, combat) is not { } intent) return;
            var stopped = resolved?.Invoke() != false && Stops(intent);
            expected.Add(stopped ? 0 : 1);
            passed.Add(preview ? game.Services.Replacements.PreviewDamageSequence(greatest: false)(intent)?.Amount ?? 0
                : DamageFunnel.Deal(recipient, 1, source, combat));
        }

        bool Stops(DamageIntent intent)
        {
            var anchor = self ?? liveSource?.Invoke();
            return casters.Any(caster => match.Matches(intent, new(caster, anchor?.Ref, anchor,
                Binding(match.From), Binding(match.To), chosen.GetValueOrDefault(caster))));
        }

        ImmutableHashSet<DamageObject>? Binding(DamageEndpoint endpoint) =>
            EffectDef.PreventAllDamageThisTurn.TakesSlot(endpoint)
                ? slots[endpoint.Slot].Chosen.Select(EffectDef.PreventAllDamageThisTurn.DamageObjectOf).ToImmutableHashSet() : null;
    }
}
