using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SimpleActivationGame
{
    internal Func<Task> ArrangeColorProof(ColorChangeWitness color)
    {
        var witnesses = new List<(object Target, bool Legal)>();
        var foe = InstructionGame.Opponent(_game, _you);
        if (color.Target is { } noun)
        {
            const string control = " you control";
            var ownOnly = noun.EndsWith(control, StringComparison.Ordinal);
            var type = ownOnly ? noun[..^control.Length] : noun == "spell or permanent" ? "permanent" : noun;
            foreach (var player in new[] { _you, foe })
            {
                var artifact = CardDefinition.Artifact("Color witness", "{G}").Build();
                Permanent[] permanents =
                [
                    (Permanent)_game.Place(player, "Ornithopter"),
                    (Permanent)_game.Place(player, "Grizzly Bears"),
                    _game.Place(player, (Permanent)DefinitionBuild.Build(artifact, player)),
                ];
                foreach (var permanent in permanents)
                    witnesses.Add((permanent, !color.TargetsOnlySpell && (!ownOnly || player == _you)
                        && TapNouns.Names(type, permanent)));
            }
            if (color.TargetsSpell)
            {
                var creatureSpell = _game.PushSpell(foe, _game.Game.CreateCard(foe, "Grizzly Bears"));
                var admitsCreatureSpell = noun != "instant or sorcery spell";
                witnesses.Add((creatureSpell, admitsCreatureSpell));
                if (color.TargetsOnlySpell && admitsCreatureSpell) _instructionTarget = creatureSpell;
            }
            if (!color.TargetsOnlySpell)
                _instructionTarget = witnesses.Last(witness => witness.Legal).Target;
        }

        var affected = _instructionTarget ?? _source.AttachedTo ?? _source;
        var lasting = affected is Spell { Card: Permanent entrant } ? entrant : affected as Permanent;
        IEnumerable<ManaColor> before = lasting is null ? [] : CurrentCharacteristics.Colors(lasting);
        return async () =>
        {
            if (witnesses.Count > 0)
            {
                var offered = _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates;
                foreach (var (target, legal) in witnesses) Assert.Equal(legal, offered.Contains(target));
            }
            if (lasting is null)
            {
                // An instant leaves the stack before cleanup can start (CR 500.2).
                var spell = Assert.IsType<Spell>(affected);
                var change = Assert.Single(spell.ColorState!.Changes);
                Assert.Equal(color.UntilCleanup ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite, change.Duration);
                return;
            }
            var changed = CurrentCharacteristics.Colors(lasting);
            var turn = _game.Context(_you).TurnNumber;
            await _game.PlayOnAsync(_you, turn, turn);
            Assert.True(CurrentCharacteristics.Colors(lasting).SetEquals(color.UntilCleanup ? before : changed), _line);
        };
    }
}
