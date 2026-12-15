using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Tokens;
using Majik.Core.Tests.Snapshots;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #3703, CR 707.2 — a copy has every ability of what it copies. For each permanent card that is a
/// definition, each frame of its face is on a token that is a copy of it (also with the effect's own
/// exceptions) and on a permanent that becomes a copy of it, bound to the copy. A kind of frame this
/// guard has no case for fails it, so a new frame cannot be added without saying how a copy shows it;
/// a frame whose materialization makes nothing on a copy fails it too. Each static ability
/// (<see cref="AbilityDef.Static"/>, no frame) is an effect of the copy's own.
/// </summary>
[Trait("Category", "Guard")]
public class CopiedDefinitionCardsGuardTests
{
    private static readonly CardType[] PermanentTypes =
        [CardType.Creature, CardType.Artifact, CardType.Enchantment, CardType.Land, CardType.Planeswalker];

    [Fact]
    public void EveryFrameOfEveryDefinitionCard_IsOnItsTokenCopy_AndOnAPermanentThatBecomesItsCopy()
    {
        var names = NamedCardFactory.GeneratedDefinitionNames
            .Where(n => PermanentTypes.Contains(NamedCardFactory.DefinitionOf(n)!.Faces[0].Printed.Types[0]))
            .ToList();
        names.Should().NotBeEmpty("a guard over no card proves nothing");
        var frameKinds = new HashSet<Type>();

        foreach (var name in names)
        {
            var definition = NamedCardFactory.DefinitionOf(name)!;
            var frames = definition.Faces[0].Abilities.OfType<FrameDef>().ToList();
            var statics = definition.Faces[0].Abilities.OfType<AbilityDef.Static>().ToList();
            foreach (var frame in frames) frameKinds.Add(frame.GetType());

            // A token that's a copy.
            foreach (var except in new CopyExceptions?[] { null, new CopyExceptions(Name: "Renamed") })
            {
                var game = new TestGame();
                var source = (Permanent)game.Place(game.Alice, name);
                var before = game.Services.Replacements.Count;
                var token = TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones, except).Single();
                Observe($"{name}, token copy", frames, token, game.Services.Replacements.Count - before);
                ObserveStatics($"{name}, token copy", statics, token);
                token.Definition.Should().BeSameAs(definition, $"{name}: built as the card is built");
            }

            // A permanent that becomes a copy (and one that enters as one: the same call).
            {
                var game = new TestGame();
                var source = (Permanent)game.Place(game.Alice, name);
                var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                var before = game.Services.Replacements.Count;
                CopyEffects.RegisterCopy(game.Services.Effects, target, source);
                game.Services.Effects.SyncAbilityGrants();
                Observe($"{name}, becomes a copy", frames, target, game.Services.Replacements.Count - before);
                ObserveStatics($"{name}, becomes a copy", statics, target);
            }
        }

        frameKinds.Should().Contain(typeof(EquipDef));
        frameKinds.Should().Contain(typeof(ActivatedAbilityDef)).And.Contain(typeof(AsEntersChoiceDef),
            "the guard reaches every kind of frame the pilot has");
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
            Name = "Elvish Visionary", TypeLine = "Creature — Elf", Power = "1", Toughness = "1",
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
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var wake = (Permanent)NamedCardFactory.Create("Mirari's Wake", game.Bob, withEffects ? game.Services.Effects : null);
        game.Place(game.Bob, wake);
        TokenFactory.CreateCopies(wake, game.Alice);
        bear.Power.Should().Be(expectedPower);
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
    [InlineData("Keywords/OffspringAbility.cs", true)]
    [InlineData("CardData/Factories/ScuteSwarmFactory.cs", true)]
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
            // Scute Swarm also creates an ordinary Insect when its controller has fewer than six lands.
            if (path.EndsWith("/ScuteSwarmFactory.cs", StringComparison.Ordinal))
                code = code.Replace("TokenFactory.CreateOnBattlefield(VanillaInsectSpec,", "", StringComparison.Ordinal);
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

    private static void Observe(string what, IReadOnlyList<FrameDef> frames, Permanent copy, int replacementsMade)
    {
        var expectedReplacements = 0;
        foreach (var frame in frames)
        {
            switch (frame)
            {
                case ActivatedAbilityDef activated:
                    ObserveActivation(activated);
                    break;
                case PrintedTransformCreatureFaces.PrintedActivation printed:
                    ObserveActivation(printed.Ability);
                    break;
                case RuleEffects.BlockPermission permission:
                    copy.ActiveEffects!.RegisteredEffects.Where(effect => effect is IDefinedEffect defined
                            && ReferenceEquals(defined.Anchor, copy) && defined.Def.Equals(permission.Definition)
                            && effect.IsLive())
                        .Should().ContainSingle($"{what}: the copy has its own live blocking permission");
                    break;
                case PrintedTransformCreatureFaces.TapMana mana:
                    copy.Abilities.OfType<ManaAbility>().Select(a => a.ManaGenerated.ToBraceString())
                        .Should().Equal(mana.Outputs, what);
                    break;
                case StaticKeywordGrant or GrantedCombatHit:
                    copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>().Where(effect =>
                        ReferenceEquals(effect.Anchor, copy) && effect.Layer == Layer.Abilities
                        && effect.IsLive()).Should().HaveCount(frames.Count(f => f is StaticKeywordGrant or GrantedCombatHit),
                            $"{what}: one grant of the copy's own for each such frame");
                    break;
                case AsEntersChoiceDef:
                    expectedReplacements++;
                    break;
                case TriggeredAbilityDef:
                    copy.Abilities.OfType<TriggeredAbility>()
                        .Count(a => a.KeywordName is null && ReferenceEquals(a.Source, copy))
                        .Should().Be(frames.OfType<TriggeredAbilityDef>().Count(), $"{what}: the triggered abilities are the copy's own");
                    break;
                case EquipDef equip:
                    copy.Abilities.OfType<EquipActivatedAbility>()
                        .Count(a => ReferenceEquals(a.Source, copy) && a.EquipCost.Equals(Majik.Core.ValueObjects.ManaCost.Parse(equip.Cost)))
                        .Should().Be(1, $"{what}: the copy equips itself");
                    copy.HasEffectiveKeyword("Equip").Should().BeTrue($"{what}: the keyword is copiable (CR 707.2)");
                    break;
                case StaticNoncombatDamagePreventionDef:
                    // The shield is a prevention effect in force while the copy is on the battlefield (CR 615.1, 611.3a).
                    expectedReplacements++;
                    break;
                case CostModifierDef modifier:
                    copy.Abilities.OfType<Majik.Core.Costs.CostModifierAbility>()
                        .Count(a => ReferenceEquals(a.Definition, modifier))
                        .Should().Be(1, $"{what}: the copy has its own cost modifier");
                    break;
                default:
                    Assert.Fail($"{what}: {frame.GetType().Name} has no case in this guard: say how a copy shows it.");
                    break;
            }
        }

        replacementsMade.Should().Be(expectedReplacements, $"{what}: the replacements its frames make, and no other");

        void ObserveActivation(ActivatedAbilityDef activated) =>
            copy.Abilities.OfType<ActivatedAbility>()
                .Count(a => ReferenceEquals(a.Definition, activated) && ReferenceEquals(a.Source, copy))
                .Should().BeGreaterThanOrEqualTo(1, $"{what}: the activated ability is the copy's own");
    }
}
