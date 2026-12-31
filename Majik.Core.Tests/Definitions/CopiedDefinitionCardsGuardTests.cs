using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tests.Definitions.Cases;
using Majik.Core.Tokens;
using Majik.Core.Tests.Snapshots;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #3703, CR 707.2 — a copy has every ability of what it copies. For each permanent card that is a
/// definition, each frame of its face is on a token that is a copy of it (also with the effect's own
/// exceptions) and on a permanent that becomes a copy of it, bound to the copy. What a copy shows for a frame is
/// the frame's case (<see cref="FrameCase{T}"/>, #6085), so a new frame cannot be added without saying how a copy shows it;
/// a frame whose materialization makes nothing on a copy fails it too. Each static ability
/// (<see cref="AbilityDef.Static"/>, no frame) is an effect of the copy's own.
/// </summary>
[Trait("Category", "Guard")]
public class CopiedDefinitionCardsGuardTests
{
    private static readonly CardType[] PermanentTypes =
        [CardType.Creature, CardType.Artifact, CardType.Enchantment, CardType.Land, CardType.Planeswalker];

    // CR 303.4f. Try each kind of host a restricted enchant ability may name.
    private static object LegalHost(TestGame game, Permanent aura)
    {
        if (AuraEnchant.CanEnchant(aura, game.Bob)) return game.Bob;
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        creature.Tap();
        if (AuraEnchant.CanEnchant(aura, creature)) return creature;
        var opposingCreature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (AuraEnchant.CanEnchant(aura, opposingCreature)) return opposingCreature;
        var artifact = (Permanent)game.Place(game.Alice, "Sol Ring");
        if (AuraEnchant.CanEnchant(aura, artifact)) return artifact;
        var land = (Permanent)game.Place(game.Alice, "Forest");
        if (AuraEnchant.CanEnchant(aura, land)) return land;
        var graveyardCreature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        Assert.True(AuraEnchant.CanEnchant(aura, graveyardCreature), aura.Name);
        return graveyardCreature;
    }

    [Fact]
    public async Task EveryFrameOfEveryDefinitionCard_IsOnItsTokenCopy_AndOnAPermanentThatBecomesItsCopy()
    {
        var names = NamedCardFactory.GeneratedDefinitionNames
            .Where(n => PermanentTypes.Contains(NamedCardFactory.DefinitionOf(n)!.Faces[0].Printed.Types[0]))
            .ToList();
        names.Should().NotBeEmpty("a guard over no card proves nothing");
        var reached = new HashSet<Type>();
        var problems = new List<string>();

        foreach (var name in names)
        {
            var definition = NamedCardFactory.DefinitionOf(name)!;
            var face = definition.Faces[0];
            var aura = face.Printed.Subtypes.Contains(CardSubtype.Aura);
            var statics = face.Abilities.OfType<AbilityDef.Static>().ToList();
            // CR 301.5c, 707.2: Equipment copies come unattached. Give an attachment-dependent frame a host
            // so the guard can still require a live effect anchored on the copy.
            var needsEquippedHost = face.Printed.Subtypes.Contains(CardSubtype.Equipment)
                && face.Abilities.Any(ability => ability is RuleEffects.BlockPairRule { Definition.Affects: AttachedToSelector }
                    or RuleEffects.BlockPermission { Definition.Affects: AttachedToSelector }
                    or RuleEffects.StaticCombatRule { Affects: AttachedToSelector }
                    or StaticTapManaGrant { Affected: ObjectFilter.And(ObjectFilter.IsTheAttachedHost, _) });

            // A token that's a copy.
            foreach (var except in new CopyExceptions?[]
                { null, new CopyExceptions(Name: "Renamed", AddSupertypes: [CardSupertype.Legendary]) })
            {
                using var game = new TestGame();
                game.UseRiotCounterForUnscriptedEntry();
                // Keep the donor's own token-creation replacements inactive (CR 113.6, 614.16).
                var source = (Permanent)game.Place(game.Alice, name, ZoneType.Exile);
                // CR 303.4f, 707.2: a new Aura token needs its own legal host as it enters.
                var entry = aura ? AuraEntry.AttachedTo(LegalHost(game, source)) : null;
                var before = game.Services.Replacements.Count;
                // CR 702.155a, 614.12: a read-ahead Saga asks for its chapter on an awaited entry only.
                var asks = face.Abilities.OfType<ReadAheadDef>().Any();
                if (asks) game.Script(game.Alice).QueueMode(0);
                var token = (asks
                    ? await TokenFactory.CreateCopiesAsync(source, game.Alice,
                        new ResolutionContext(game.Alice, null, game.Context(game.Alice), []), 1, game.Services.Zones, except, auraEntry: entry)
                    : TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones, except, auraEntry: entry))
                    .Should().ContainSingle($"{name}: one token copy enters").Which;
                if (needsEquippedHost) EquipCopy(game, token, face);
                // CR 122.1c, 122.6: a copy can enter with its own shield. Count its intrinsic
                // replacement separately from the copied entry replacement.
                var intrinsic = token.Counters.Count(CounterType.Shield) > 0 ? 1 : 0;
                problems.AddRange(FrameExpectations.CopyProblems($"{name}, token copy", face, token,
                    game.Services.Replacements.Count - before - intrinsic, DefinitionCases.All, reached));
                ObserveStatics($"{name}, token copy", statics, token);
                if (except is not null)
                    token.Supertypes.Should().ContainSingle(type => type == CardSupertype.Legendary,
                        $"{name}: the added supertype is the token's own (CR 205.4, 707.9b)");
                token.Definition.Should().BeSameAs(definition, $"{name}: built as the card is built");
            }

            // A permanent that becomes a copy (and one that enters as one: the same call).
            {
                using var game = new TestGame();
                var source = (Permanent)game.Place(game.Alice, name);
                var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                var before = game.Services.Replacements.Count;
                CopyEffects.RegisterCopy(game.Services.Effects, target, source);
                if (aura) target.AttachAura(LegalHost(game, target));
                if (needsEquippedHost) EquipCopy(game, target, face);
                game.Services.Effects.SyncAbilityGrants();
                problems.AddRange(FrameExpectations.CopyProblems($"{name}, becomes a copy", face, target, game.Services.Replacements.Count - before, DefinitionCases.All, reached));
                ObserveStatics($"{name}, becomes a copy", statics, target);
            }
        }

        problems.Should().BeEmpty();
        FrameExpectations.Unreached(DefinitionCases.All, reached, onACopy: true).Should().BeEmpty(
            "a case that says what a copy shows is proved by a card that has the frame");
    }

    private static void EquipCopy(TestGame game, Permanent copy, FaceDef face)
    {
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (face.Abilities.Any(ability => ability is RuleEffects.StaticCombatRule
            { Affects: AttachedToSelector, Changes: [RuleChange.AttacksAsThoughNoDefender] }))
            game.Services.Effects.Register(AbilityEffects.Grant(bearer, "Defender"));
        copy.AttachTo(bearer);
    }

    // Rule 707.9b: even a second-generation copy whose name is another real card's
    // keeps the exact original build. Two different definitions can have the same printed name.
    [Theory]
    [InlineData("Fiery Hellhound")]
    [InlineData("Elvish Visionary")]
    [InlineData("Unregistered donor")]
    public void RenamingAndRecopyingCannotSelectABuildByName(string name)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature(name, "{G}", 2, 3)
            .Activated(static c => c.Tap(), static t => { },
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(3), QuantityDef.Of(0))).Build();
        var donor = game.Place(game.Bob, (Creature)DefinitionBuild.Build(definition, game.Bob));
        var first = TokenFactory.CreateCopies(donor, game.Alice, except: new CopyExceptions(Name: "Clone")).Single();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, host, first);
        var next = TokenFactory.CreateCopies(host, game.Bob).Single();

        foreach (var copy in new[] { first, host, next })
        {
            game.Services.Effects.Compute(copy).Name.Should().Be("Clone");
            var ability = copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
            ability.Definition.Should().BeSameAs(definition.Faces[0].Abilities.Single());
            ability.Source.Should().BeSameAs(copy);
        }
        next.Definition.Should().BeSameAs(definition);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothCopiersKeepTheOriginalBinderRowEvenWhenTheGameHasANamedFactory(bool directBinder)
    {
        using var game = new TestGame();
        var row = new CardEntity
        {
            Name = "Mulldrifter", TypeLine = "Creature — Elemental", Power = "1", Toughness = "1",
            OracleText = "{R}: This creature gets +1/+0 until end of turn."
        };
        var services = game.Services;
        var rows = new FixtureCardRepository([row]);
        var donor = (Permanent)(directBinder ? new ScryfallCardFactory(rows).Create(row.Name, game.Bob)
            : DeckCardBuilder.Build(row.Name, game.Bob, rows, services.Replacements, services.Effects, services.Triggers,
                services.Zones, services.EventBus, routeThroughNamedFactories: false, services));
        game.Place(game.Bob, donor);
        var token = TokenFactory.CreateCopies(donor, game.Alice).Single();
        var clone = (Permanent)game.Place(game.Alice, "Clone");
        CopyEffects.RegisterCopy(services.Effects, clone, token);

        foreach (var copy in new[] { token, clone })
        {
            copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which.Source.Should().BeSameAs(copy);
            copy.Abilities.OfType<TriggeredAbility>().Should().BeEmpty("the factory's draw trigger was never on this donor");
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public void ADirectFactoryCopyKeepsTheSelectedOverloadsStaticRegistrations(bool withEffects, int expectedPower)
    {
        using var game = new TestGame();
        var cat = (Creature)game.Place(game.Alice, "Savannah Lions");
        var anthem = (Permanent)NamedCardFactory.Create("Kaheera, the Orphanguard", game.Bob, withEffects ? game.Services.Effects : null);
        game.Place(game.Bob, anthem);
        TokenFactory.CreateCopies(anthem, game.Alice);
        cat.Power.Should().Be(expectedPower);
    }

    [Fact]
    public void ACopyOfAPredefinedRoleAppliesItsStaticAbilitiesToItsOwnHost()
    {
        using var game = new TestGame();
        var first = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var second = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var original = TokenFactory.CreatePredefined(PredefinedToken.MonsterRole, game.Bob, attachedTo: first).Single();
        var recipient = game.Place(game.Alice, new Enchantment("Copying Aura", "", subtypes: [CardSubtype.Aura]));
        recipient.AttachTo(second);
        CopyEffects.RegisterCopy(game.Services.Effects, recipient, original);
        foreach (var host in new[] { first, second })
        {
            host.Power.Should().Be(3);
            host.HasEffectiveKeyword("Trample").Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncubatorTokenCopyIsBuiltWithTheFaceTheDonorShows(bool transformed)
    {
        using var game = new TestGame();
        var original = TokenFactory.CreatePredefined(PredefinedToken.Incubator, game.Alice, plusOneCounters: 3).Single();
        if (transformed) original.MdfcState!.Transform();
        var token = TokenFactory.CreateCopies(original, game.Bob).Single();
        token.MdfcState.Should().NotBeNull();
        (token.UpBackFace is not null).Should().Be(transformed);
        token.GetEffectiveName().Should().Be(original.GetEffectiveName());
        token.Abilities.OfType<ActivatedAbility>().Count().Should().Be(original.Abilities.OfType<ActivatedAbility>().Count());
    }

    [Theory]
    [InlineData("Keywords/Embalm.cs", true)]
    [InlineData("Keywords/LinkedEntryCopies.cs", true)]
    [InlineData("Keywords/OffspringAbility.cs", false)]
    [InlineData("Keywords/SquadAbility.cs", false)]
    [InlineData("CardData/Factories/VaultbornTyrantFactory.cs", true)]
    [InlineData("Effects/CopyEffects.cs", false)]
    [InlineData("Effects/CopiedRegistrations.cs", false)]
    [InlineData("Definitions/CopiedFace.cs", false)]
    [InlineData("Tokens/TokenFactory.cs", false)]
    public void DonorCopiesUseTheActualBuild(string path, bool printedInstruction)
    {
        var lines = File.ReadAllLines(Path.Combine(Ratchet.RepoRoot(), "Majik.Core", path));
        var code = string.Join("\n", lines.Select(line => line.Split("//")[0]));
        code.Should().NotMatchRegex(@"\b(?:CreateCard|GetByName|DefinitionOf)\s*\(|\bNamedCardFactory\s*\.",
            $"{path} must use the build carried by the source object");
        if (printedInstruction)
        {
            code.Should().Contain("await TokenFactory.CreateCopiesAsync(").And.Contain("sourceObject:");
            code.Should().NotMatchRegex(@"\bCreateOnBattlefield\s*\(|\bIsToken\s*=\s*true|\bMarkAsToken\s*\(",
                $"{path} delegates donor-backed token creation to TokenFactory");
        }
    }

    // CR 707.2, 611.3a — one effect for each static ability, of the copy. It is not live while an Equipment
    // that is a copy is attached to nothing, so the registered effects are counted.
    private static void ObserveStatics(string what, IReadOnlyList<AbilityDef.Static> statics, Permanent copy)
    {
        foreach (var ability in statics)
            copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
                .Count(effect => ReferenceEquals(effect.Anchor, copy) && effect.Def.Equals(ability.Effect))
                .Should().Be(statics.Count(s => s == ability), $"{what}: the static ability is the copy's own");
    }
}
