using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttachedLayerTransformationInAGameTests
{
    private sealed record Result(int Power, int Toughness, string? Type = null, string? Keyword = null,
        ManaColor? Color = null, bool AddsColor = false, bool LosesFlying = false, bool LosesAll = false,
        bool ReplacesSubtypes = false, bool ReplacesCardTypes = false, bool Colorless = false, bool CantAttack = false, bool CantBlock = false,
        bool IsArtifactCreature = false);

    private static readonly IReadOnlyDictionary<string, Result> Expected = new Dictionary<string, Result>(StringComparer.Ordinal)
    {
        ["Alien Symbiosis"] = new(9, 10, "Symbiote", "Menace"),
        ["Almost Perfect"] = new(9, 10, Keyword: "Indestructible"),
        ["Amorphous Axe"] = new(11, 9, "all"),
        ["Amphibian Downpour"] = new(1, 1, "Frog", Color: ManaColor.Blue, LosesAll: true, ReplacesSubtypes: true, ReplacesCardTypes: true),
        ["Angelic Armaments"] = new(10, 11, "Angel", "Flying", ManaColor.White, AddsColor: true),
        ["Arachnoform"] = new(10, 11, "all", "Reach"),
        ["Colossus Hammer"] = new(18, 19, LosesFlying: true),
        ["Darksteel Mutation"] = new(0, 1, "Insect", "Indestructible", LosesAll: true, ReplacesSubtypes: true,
            ReplacesCardTypes: true, IsArtifactCreature: true),
        ["Deep Freeze"] = new(0, 4, "Wall", "Defender", ManaColor.Blue, AddsColor: true, LosesAll: true),
        ["Demonic Embrace"] = new(11, 10, "Demon", "Flying"),
        ["Dub"] = new(10, 11, "Knight", "First strike"),
        ["Eaten by Piranhas"] = new(1, 1, "Skeleton", Color: ManaColor.Black, LosesAll: true, ReplacesSubtypes: true, ReplacesCardTypes: true),
        ["Eye of Nidhogg"] = new(4, 2, "Dragon", "Flying|Deathtouch", ManaColor.Black, ReplacesSubtypes: true),
        ["Fog on the Barrow-Downs"] = new(8, 9, "Spirit", ReplacesSubtypes: true, CantAttack: true, CantBlock: true),
        ["Fresh Start"] = new(3, 9, LosesAll: true),
        ["Frogify"] = new(1, 1, "Frog", Color: ManaColor.Blue, LosesAll: true, ReplacesSubtypes: true, ReplacesCardTypes: true),
        ["Ghoulflesh"] = new(7, 8, "Zombie", Color: ManaColor.Black, AddsColor: true),
        ["Gigantiform"] = new(8, 8, Keyword: "Trample"),
        ["Grounded"] = new(8, 9, LosesFlying: true),
        ["Ichthyomorphosis"] = new(0, 1, "Fish", Color: ManaColor.Blue, LosesAll: true, ReplacesSubtypes: true),
        ["Illusory Wrappings"] = new(0, 2),
        ["Kasmina's Transmutation"] = new(1, 1, LosesAll: true),
        [Transformation] = new(3, 3, "Elk", Color: ManaColor.Green, LosesAll: true, ReplacesSubtypes: true, ReplacesCardTypes: true),
        ["Lignify"] = new(0, 4, "Treefolk", LosesAll: true, ReplacesSubtypes: true),
        ["Magebane Armor"] = new(10, 13, LosesFlying: true),
        ["Monk's Fist"] = new(9, 9, "Monk"),
        ["Mystic Subdual"] = new(6, 9, LosesAll: true),
        ["Noggle the Mind"] = new(1, 1, "Noggle", LosesAll: true, ReplacesSubtypes: true, Colorless: true),
        ["On Serra's Wings"] = new(9, 10, "legendary", "Flying|Vigilance|Lifelink"),
        ["Raven Wings"] = new(9, 9, "Bird", "Flying"),
        ["Reduce in Stature"] = new(0, 2),
        ["Reprobation"] = new(0, 1, "Coward", LosesAll: true, ReplacesSubtypes: true, ReplacesCardTypes: true),
        ["Retro-Mutation"] = new(0, 1, "Turtle", LosesAll: true, ReplacesSubtypes: true, CantAttack: true),
        ["Runed Stalactite"] = new(9, 10, "all"),
        ["Short Circuit"] = new(5, 9, LosesFlying: true),
        ["Silverskin Armor"] = new(9, 10, "artifact"),
        ["Sinister Strength"] = new(11, 10, Color: ManaColor.Black),
        ["Sky Tether"] = new(8, 9, Keyword: "Defender", LosesFlying: true),
        ["Spider-Man No More"] = new(1, 1, "Citizen", "Defender", LosesAll: true, ReplacesSubtypes: true),
        ["Spider-Suit"] = new(10, 11, "Spider|Hero"),
        ["Stalactite Dagger"] = new(9, 10, "all"),
        ["Stasis Field"] = new(0, 2, Keyword: "Defender", LosesAll: true),
        ["Tall as a Beanstalk"] = new(11, 12, "Giant", "Reach"),
        ["Tightening Coils"] = new(2, 9, LosesFlying: true),
        ["Utter Insignificance"] = new(1, 1, LosesAll: true),
        ["Warrior's Sword"] = new(11, 11, "Warrior"),
    };

    private static readonly AttachedLayerTransformationFamily Family = new();

    public static bool Plays(CardEntity card, PrintedLine _) =>
        Expected.ContainsKey(card.Name) && NamedCardFactory.DefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play, canPlay: Expected.ContainsKey);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachAttachmentChangesOnlyItsCurrentBearer(string name)
    {
        await Play(name);
        using (Table.SeatAtLeast(4)) await Play(name);
    }

    private static async Task Play(string name)
    {
        var expected = Expected[name];
        using var game = Table.New(deck: ScenarioKit.Library);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var equipment = TypeLineParser.Parse(row.TypeLine).Subtypes.Contains(CardSubtype.Equipment);
        string[] granted = expected.Keyword?.Split('|') ?? [];
        var initiallyFlying = !granted.Contains("Flying");
        var initiallyArtifact = expected.Type != "artifact";
        var host = CreateHost(equipment ? game.Alice : game.Bob);
        var other = CreateHost(game.Alice);
        Permanent? stormHost = null;
        if (name == "Amphibian Downpour")
        {
            stormHost = CreateHost(game.Bob);
            await ScenarioKit.Cast(game, game.Alice, "Mishra's Bauble", "");
            await game.ResolveAsync();
        }
        var cast = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, KeywordLines.Mana(row.ManaCost!),
            equipment ? [] : [host]);
        if (stormHost is not null) game.Script(game.Alice).QueueTargets([stormHost]);
        await game.ResolveAsync();
        if (name == "Stalactite Dagger")
        {
            var token = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
            Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Empty(game.Services.Effects.EffectiveColors(token));
            Assert.True(token.HasEffectiveKeyword("Changeling"));
            Assert.True(CurrentCharacteristics.HasSubtype(token, CardSubtype.Noggle));
        }
        if (equipment)
        {
            CheckRestored(host);
            var equip = Assert.Single(cast.Abilities.OfType<EquipActivatedAbility>());
            KeywordLines.Give(game, game.Alice, equip.EquipCost.ToString());
            Assert.True(await game.ActivateAsync(game.Alice, equip, host));
            await game.ResolveAsync();
        }
        Assert.Same(host, cast.AttachedTo);
        if (stormHost is not null)
        {
            var copy = Assert.Single(stormHost.Attachments);
            Assert.True(copy.IsToken);
            Assert.Equal(name, copy.Name);
            Assert.True(CurrentCharacteristics.HasSubtype(stormHost, CardSubtype.Frog));
            Assert.Equal((2, 2), (stormHost.GetEffectivePower(), stormHost.GetEffectiveToughness()));
            ScenarioKit.Leave(game, copy);
            CheckRestored(stormHost);
        }
        Assert.Equal((expected.Power + 1, expected.Toughness + 1), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.Equal(!expected.ReplacesSubtypes || expected.Type == "all", CurrentCharacteristics.HasSubtype(host, CardSubtype.Bat));
        Assert.Equal(!expected.ReplacesSubtypes || expected.Type == "all", CurrentCharacteristics.HasSubtype(host, CardSubtype.Wizard));
        Assert.Equal(expected.Type == "artifact" || expected.IsArtifactCreature || initiallyArtifact && !expected.ReplacesCardTypes,
            CurrentCharacteristics.HasType(host, CardType.Artifact));
        Assert.Equal(expected.Type == "legendary", host.HasEffectiveSupertype(CardSupertype.Legendary));
        if (expected.Type == "all")
            Assert.All(CreatureTypes.AllSubtypes, type => Assert.True(CurrentCharacteristics.HasSubtype(host, type), type.ToString()));
        else if (expected.Type is { } types && types is not ("artifact" or "legendary"))
            Assert.All(types.Split('|'), type => Assert.True(CurrentCharacteristics.HasSubtype(host, Enum.Parse<CardSubtype>(type))));
        Assert.Equal(!expected.LosesAll, host.HasEffectiveKeyword("Haste"));
        Assert.Equal(granted.Contains("Flying") || initiallyFlying && !expected.LosesAll && !expected.LosesFlying,
            host.HasEffectiveKeyword("Flying"));
        Assert.All(granted, keyword => Assert.True(host.HasEffectiveKeyword(keyword)));
        var colors = game.Services.Effects.EffectiveColors(host);
        Assert.Equal(!expected.Colorless && (expected.Color is null || expected.AddsColor), colors.Contains(ManaColor.Red));
        if (expected.Color is { } color) Assert.Contains(color, colors);
        if (expected.Colorless) Assert.Empty(colors);
        Assert.Equal(expected.CantAttack, game.Services.Effects.HasRestriction(host, CombatRestriction.CannotAttack));
        Assert.Equal(expected.CantBlock, game.Services.Effects.HasRestriction(host, CombatRestriction.CannotBlock));
        CheckRestored(other);
        ScenarioKit.Leave(game, cast);
        CheckRestored(host);

        Permanent CreateHost(Majik.Core.Players.Player player)
        {
            var definition = CardDefinition.Creature("Grizzly Bears", "{2}{R}", 8, 9)
                .WithSubtypes(CardSubtype.Bat, CardSubtype.Wizard)
                .WithAbility(new Majik.Core.Layers.AbilityDef.Keyword("Haste"));
            if (initiallyFlying) definition.WithAbility(new Majik.Core.Layers.AbilityDef.Keyword("Flying"));
            if (initiallyArtifact) definition.WithType(CardType.Artifact);
            var creature = (Permanent)game.Place(player, DefinitionBuild.Build(definition.Build(), player));
            CountersService.Add(creature, CounterType.PlusOnePlusOne);
            return creature;
        }

        void CheckRestored(Permanent bearer)
        {
            Assert.Equal((9, 10), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
            Assert.True(CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Bat));
            Assert.True(CurrentCharacteristics.HasSubtype(bearer, CardSubtype.Wizard));
            Assert.Equal(initiallyArtifact, CurrentCharacteristics.HasType(bearer, CardType.Artifact));
            Assert.False(bearer.HasEffectiveSupertype(CardSupertype.Legendary));
            Assert.Equal(initiallyFlying, bearer.HasEffectiveKeyword("Flying"));
            Assert.True(bearer.HasEffectiveKeyword("Haste"));
            Assert.Equal(ManaColor.Red, Assert.Single(game.Services.Effects.EffectiveColors(bearer)));
            Assert.False(game.Services.Effects.HasRestriction(bearer, CombatRestriction.CannotAttack));
            Assert.False(game.Services.Effects.HasRestriction(bearer, CombatRestriction.CannotBlock));
        }
    }
}
