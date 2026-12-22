using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// CR 613.1d, 613.6 — the supertype read that stops at the type layers gives the answer of the full pass. Random
/// boards take supertype effects, copies, animations, ability losses, ability grants, control changes, face-down
/// permanents and departures, one after another and with no invalidation of the test's own. After each, every
/// permanent is asked from inside the passes of layers 5, 6 and 7c and from outside a pass, and each answer is
/// compared with a full pass over empty caches, and that with the layer engine.
/// </summary>
public sealed class SupertypeReadAgreementTests
{
    private static readonly CardSupertype[] Supertypes = [CardSupertype.Legendary, CardSupertype.Snow, CardSupertype.Basic];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheShortRead_GivesTheFullPassesSupertypes_OnRandomBoards(int block)
    {
        const int boards = 15, steps = 25;
        using var faults = EngineDiagnostics.Collect();
        var reads = 0;
        var engineChecks = 0;
        for (var i = 0; i < boards; i++)
        {
            using var board = new RandomBoard(block * 1000 + i);
            for (var step = 0; step < steps; step++)
            {
                board.Change();
                board.Check();
            }
            board.CheckACopy();
            reads += board.ReadsInsideAPass;
            engineChecks += board.EngineChecks;
        }
        faults.Faults.Should().BeEmpty();
        reads.Should().BeGreaterThan(boards * steps, "the reads must be made inside a pass");
        engineChecks.Should().BeGreaterThan(boards, "the layer engine must be asked");
    }

    private sealed class RandomBoard : IDisposable
    {
        private readonly TestGame _game = new(carol: new());
        private readonly System.Random _random;
        private readonly List<ContinuousEffect> _registered = [];
        private readonly List<string> _log = [];
        private readonly Dictionary<Permanent, HashSet<CardSupertype>> _expected = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Permanent, string> _whole = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<Permanent> _copies = new(ReferenceEqualityComparer.Instance);
        private readonly int _seed;
        // Whether a layer 4 effect may change what another one affects or whether it exists (CR 305.7). The live pass does not order such a pair
        // by dependency (CR 613.8, majik#4592) and the layer engine does, so those boards are compared with the full pass alone.
        private readonly bool _typeSelectors;
        private bool _comparing;

        public int ReadsInsideAPass { get; private set; }
        public int EngineChecks { get; private set; }

        private ContinuousEffectsService Effects => _game.Services.Effects;

        public RandomBoard(int seed)
        {
            _seed = seed;
            _typeSelectors = seed % 2 == 0;
            _random = new System.Random(seed);
            for (var i = 0; i < 7; i++) Place();
            foreach (var layer in new[] { Layer.Color, Layer.Abilities, Layer.PT_Modify }) Effects.Register(new Probe(this, layer));
        }

        public void Dispose() => _game.Dispose();

        private bool Coin() => _random.Next(2) == 0;
        private T Pick<T>(IReadOnlyList<T> from) => from[_random.Next(from.Count)];
        private List<Permanent> Board() => [.. _game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()];

        private void Place()
        {
            CardSupertype[] supertypes = Coin() ? [Pick(Supertypes)] : [];
            var name = $"P{_random.Next(1000)}";
            var owner = Pick(_game.Players);
            switch (_random.Next(4))
            {
                case 0: _game.Place(owner, new Land(name, supertypes, [CardSubtype.Forest])); break;
                case 1: _game.Place(owner, new Artifact(name, "1", supertypes)); break;
                default: _game.Place(owner, new Creature(name, "1G", 2, 2, supertypes: supertypes)); break;
            }
        }

        private void Register(string what, ContinuousEffect effect)
        {
            _log.Add(what);
            _registered.Add(effect);
            Effects.Register(effect);
        }

        private ObjectFilter Filter()
        {
            var supertype = ObjectFilter.Is(Pick(Supertypes));
            var one = Coin() ? supertype : !supertype;
            return _random.Next(6) switch
            {
                0 => one & ObjectFilter.YouControl,
                1 => ObjectFilter.YouControlA(one & ObjectFilter.Other),
                2 => ObjectFilter.HasAttached(one),
                3 => ObjectFilter.OnTheBattlefield(one & ObjectFilter.Is(CardType.Land)),
                4 => one & ObjectFilter.Is(CardType.Creature),
                _ => one,
            };
        }

        public void Change()
        {
            var board = Board();
            if (board.Count < 4) { Place(); board = Board(); }
            var target = Pick(board);
            var source = Pick(board);
            var supertype = Pick(Supertypes);
            var tag = $"{source.Name}->{target.Name} {supertype}";
            switch (_random.Next(19))
            {
                case 0: Register("add " + tag, TypeEffects.AddSupertype(target, supertype)); break;
                case 1: Register("remove " + tag, TypeEffects.RemoveSupertype(target, supertype)); break;
                case 2: Register("own " + tag, TypeEffects.GrantSupertype(target, supertype)); break;
                case 3:
                    Register("group " + tag, TypeEffects.GrantSupertype(source,
                        Selector.Permanents(ObjectFilter.Is(_typeSelectors ? Pick([CardType.Creature, CardType.Land, CardType.Artifact]) : CardType.Land)), supertype));
                    break;
                case 4 when _typeSelectors:
                    Register("group by supertype " + tag, TypeEffects.GrantSupertype(source,
                        Selector.Permanents(ObjectFilter.Is(Pick(Supertypes))), supertype));
                    break;
                case 5:
                    if (ReferenceEquals(target, source)) break;
                    _log.Add("copy " + tag);
                    _copies.Add(target);
                    CopyEffects.RegisterCopy(Effects, target, source, except: _random.Next(3) switch
                    {
                        0 => new CopyExceptions(RemoveSupertypes: [supertype]),
                        1 => new CopyExceptions(AddSupertypes: [supertype]),
                        _ => null,
                    });
                    break;
                case 6:
                    _log.Add("animate " + tag);
                    TypeEffects.RegisterLandAnimation(Effects, target, null, 1, 1, Coin());
                    break;
                case 7:
                    Register("static animation " + tag, new DefinedStaticEffect(ContinuousEffectDef.Of(
                        Selector.Permanents(ObjectFilter.Is(CardType.Artifact)),
                        new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                        new LayerPart.PtSet(new PtFormula(2, 2))), Layer.Type, source));
                    break;
                case 8: Register("lose all " + tag, AbilityEffects.LoseAll(target)); break;
                case 9: Register("group lose all " + tag, AbilityEffects.PermanentsLoseAll(source, Filter())); break;
                case 10: Register("grant " + tag, AbilityEffects.PermanentsHave(source, Filter(), GrantedAbility.Keyword("Flying"))); break;
                case 11:
                    Register("bonus " + tag, new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.Permanents(Filter()),
                        new LayerPart.PtModify(new PtFormula(1, 1))), Layer.PT_Modify, source));
                    break;
                case 12:
                    Register("count " + tag, new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.SourceMatching(Filter()),
                        new LayerPart.PtModify(new PtFormula(Quantity.Count(Selector.Permanents(Filter())), 1))), Layer.PT_Modify, source));
                    break;
                case 13 when _typeSelectors:
                    Register("lands " + tag, TypeEffects.SetLandTypes(source,
                        Selector.Permanents(ObjectFilter.Is(CardType.Land) & !ObjectFilter.Is(CardSupertype.Basic)), [CardSubtype.Mountain]));
                    break;
                case 14: Register("control " + tag, ControlEffects.Gain(target, Pick(_game.Players))); break;
                case 15:
                    _log.Add("face " + tag);
                    if (target.IsFaceDown) target.TurnFaceUp(); else target.MarkFaceDown();
                    break;
                case 16:
                    _log.Add("leave " + tag);
                    _game.Leave(target, Coin() ? ZoneType.Graveyard : ZoneType.Exile);
                    if (Coin()) Place();
                    break;
                case 17:
                    if (_registered.Count == 0) break;
                    var ended = Pick(_registered);
                    _log.Add("end " + ended.GetType().Name);
                    _registered.Remove(ended);
                    Effects.Unregister(ended);
                    break;
                case 18:
                    if (ReferenceEquals(target, source)) break;
                    _log.Add("attach " + tag);
                    source.AttachTo(target);
                    break;
            }
        }

        public void Check()
        {
            var board = Board();
            _expected.Clear();
            // The layer engine takes a static ability from an object that became a copy or is face down (CR 707.2, 708.2a); one the
            // test registered by hand stays in the live game.
            var asksTheEngine = !_typeSelectors
                && _registered.All(e => e.Source is not { } source || !source.IsFaceDown && !_copies.Contains(source));
            if (asksTheEngine) EngineChecks++;
            var view = LayerShadow.ViewOf(_game.Game);
            foreach (var permanent in board)
            {
                // Empty caches, and a full pass of this permanent alone.
                _expected[permanent] = Effects.Observe(() => Effects.Compute(permanent).Supertypes.ToHashSet());
                _whole[permanent] = Effects.Observe(() => Describe(Effects.Compute(permanent)));
                if (asksTheEngine)
                    view[permanent.Ref].Supertypes.Should().BeEquivalentTo(_expected[permanent], "the layer engine agrees; " + Context());
            }

            var nested = Effects.NestedFullPasses;
            _comparing = true;
            // Some results are fresh and some are not, as a game leaves them.
            foreach (var permanent in board.Where(_ => Coin()))
            {
                if (Coin()) Effects.Compute(permanent); else Effects.EffectiveTypes(permanent);
            }
            foreach (var permanent in board.OrderBy(_ => _random.Next()).ToList())
            {
                Compare(permanent, "outside a pass");
                Effects.EffectiveKeywords(permanent);
                Effects.EffectiveColors(permanent);
                // What reads a supertype (a bonus, a count, a grant) follows it too.
                Describe(Effects.Compute(permanent)).Should().Be(_whole[permanent], Context());
            }
            Effects.BumpGeneration();
            foreach (var permanent in board) Effects.Compute(permanent);
            _comparing = false;
            Effects.NestedFullPasses.Should().Be(nested, Context());
        }

        private static string Describe(PermanentCharacteristics chars) =>
            string.Join(",", chars.Types.Order()) + "|" + string.Join(",", chars.Keywords.Order())
            + (chars is CreatureCharacteristics creature ? $"|{creature.Power}/{creature.Toughness}" : "");

        /// <summary>A fork changes its own answers and not the game's.</summary>
        public void CheckACopy()
        {
            var board = Board();
            var before = board.ToDictionary(p => p, p => p.GetEffectiveSupertypes().ToHashSet());
            using (var copy = new GameCopy(_game))
            {
                using var scope = copy.Game.EnterScope();
                foreach (var permanent in board)
                {
                    var there = copy.Of(permanent);
                    there.GetEffectiveSupertypes().Should().BeEquivalentTo(before[permanent], Context());
                    there.ActiveEffects.Should().NotBeSameAs(permanent.ActiveEffects);
                    there.ActiveEffects!.Register(TypeEffects.AddSupertype(there, CardSupertype.World));
                    there.GetEffectiveSupertypes().Should().Contain(CardSupertype.World);
                }
            }
            using (_game.Game.EnterScope())
                foreach (var permanent in board)
                    permanent.GetEffectiveSupertypes().Should().BeEquivalentTo(before[permanent], Context());
        }

        private void Compare(Permanent permanent, string where)
        {
            var expected = _expected[permanent];
            if (!Effects.EffectiveSupertypes(permanent).SetEquals(expected)) Fail(permanent, where);
            foreach (var supertype in Supertypes)
                if (Effects.ContainsSupertype(permanent, supertype) != expected.Contains(supertype)
                    || Effects.HasSettledSupertype(permanent, supertype) != expected.Contains(supertype)) Fail(permanent, where);
        }

        private void Fail(Permanent permanent, string where) => throw new Xunit.Sdk.XunitException(
            $"{permanent.Name} is {string.Join(",", Effects.EffectiveSupertypes(permanent))} {where}, "
            + $"{string.Join(",", _expected[permanent])} after a full pass; {Context()}");

        private string Context() => $"seed {_seed}: {string.Join("; ", _log)}";

        private void ReadInside(Layer layer)
        {
            if (!_comparing) return;
            foreach (var permanent in _expected.Keys)
            {
                ReadsInsideAPass++;
                Compare(permanent, $"inside a pass, layer {layer}");
            }
        }

        private sealed class Probe(RandomBoard board, Layer layer) : ContinuousEffect
        {
            public override Layer Layer => layer;
            public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);

            public override bool AppliesTo(Permanent permanent)
            {
                board.ReadInside(layer);
                return false;
            }

            public override void Apply(CreatureCharacteristics chars) { }
        }
    }
}
