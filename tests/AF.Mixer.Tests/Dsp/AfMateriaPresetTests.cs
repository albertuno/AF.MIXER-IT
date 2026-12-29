using AF.Mixer.Dsp.Instruments;
using AF.Mixer.Dsp.Instruments.Materia;
using AF.Mixer.Engine.Playback;
using AF.Mixer.Model;

namespace AF.Mixer.Tests.Dsp;

/// <summary>AF Materia, Werksklänge: Gruppen, Namen, Pad und Makros, Speichern und Lautstärke.</summary>
public sealed class AfMateriaPresetTests
{
    [Fact]
    public void FactoryLibrary_HasEightGroupsOfEight_WithUniqueNames()
    {
        IReadOnlyList<InstrumentPreset<MateriaParameters>> all = MateriaPresets.All;
        Assert.Equal(64, all.Count);
        Assert.Equal(64, all.Select(preset => preset.Identifier).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(64, all.Select(preset => preset.Name.German).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(64, all.Select(preset => preset.Name.English).Distinct(StringComparer.Ordinal).Count());
        IGrouping<string, InstrumentPreset<MateriaParameters>>[] groups = [.. all.GroupBy(preset => MateriaPresets.CategoryOf(preset.Identifier))];
        Assert.Equal(8, groups.Length);
        Assert.All(groups, group => Assert.Equal(8, group.Count()));
        Assert.All(groups, group => Assert.StartsWith("AF Materia · ", group.Key, StringComparison.Ordinal));

        Assert.Equal(64, InstrumentCatalog.PresetsFor(InstrumentKind.Materia).Count);
        Assert.Equal("AF Materia", InstrumentCatalog.Info(InstrumentKind.Materia).Name.German);
        Assert.Equal(MateriaPresets.DefaultIdentifier, InstrumentCatalog.Info(InstrumentKind.Materia).DefaultPresetIdentifier);
    }

    [Fact]
    public void EveryFactorySound_UsesPadAndMacros_AndSurvivesSaving()
    {
        foreach (InstrumentPreset<MateriaParameters> preset in MateriaPresets.All)
        {
            MateriaParameters sound = preset.CreateParameters();
            Assert.True(sound.Matrix.Any(slot => slot.IsActive && slot.Source == MateriaModSource.PadX), $"{preset.Identifier}: Pad X");
            Assert.True(sound.Matrix.Any(slot => slot.IsActive && slot.Source == MateriaModSource.PadY), $"{preset.Identifier}: Pad Y");
            Assert.True(sound.Matrix.Any(slot => slot.IsActive && slot.Source is >= MateriaModSource.Macro1 and <= MateriaModSource.Macro8), $"{preset.Identifier}: Makros");
            Assert.Equal(MateriaSerializer.Encode(sound), MateriaSerializer.Encode(MateriaSerializer.TryDecode(MateriaSerializer.Encode(sound))!));
        }
    }

    [Fact]
    public void EveryFactorySound_PlaysAtTheCommonLoudness()
    {
        List<string> off = [];
        foreach (InstrumentPreset<MateriaParameters> preset in MateriaPresets.All)
        {
            double measured = InstrumentLevelCalibration.MeasurePhraseLoudness(InstrumentKind.Materia, preset.Identifier);
            double difference = measured - InstrumentLevelCalibration.TargetLufs;

            // Langsam anschwellende Klänge und sehr kurze Schläge (deren Spitze den Abgleich begrenzt) dürfen leiser sein.
            if (difference is > 2.0 or < -9.0)
            {
                off.Add($"{preset.Identifier}: {measured:F1} LUFS");
            }
        }

        Assert.True(off.Count == 0, string.Join("; ", off));
    }

    [Fact]
    public void OwnSounds_AreStoredOnTheTrack()
    {
        MateriaParameters own = MateriaPresets.Default.CreateParameters();
        own.Name = "Eigen";
        own.Bodies[0].Material = 0.31;
        TrackDefinition track = new() { InstrumentKind = InstrumentKind.Materia, PresetIdentifier = MateriaPresets.DefaultIdentifier, InstrumentData = MateriaSerializer.Encode(own) };
        Assert.Equal(0.31, ((MateriaParameters)InstrumentFactory.CreatePresetParameters(track)).Bodies[0].Material);
        Assert.Contains("Eigen", InstrumentCatalog.DescribeSound(track, System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void QuickKnobs_ChangeTheSound()
    {
        foreach (string identifier in (string[])["material", "hardness", "length", "coupling", "brightness", "space", "friction", "position", "volume"])
        {
            Assert.Contains(MateriaMacros.Definitions, definition => definition.Identifier == identifier);
            MateriaParameters low = MateriaPresets.Default.CreateParameters();
            MateriaParameters high = MateriaPresets.Default.CreateParameters();
            MateriaMacros.Apply(low, (name, normal) => name == identifier ? MateriaMacros.Definitions.First(definition => definition.Identifier == name).Minimum : normal);
            MateriaMacros.Apply(high, (name, normal) => name == identifier ? MateriaMacros.Definitions.First(definition => definition.Identifier == name).Maximum : normal);
            Assert.NotEqual(MateriaSerializer.Encode(MateriaSynthesizer.PrepareForPlaying(low)), MateriaSerializer.Encode(MateriaSynthesizer.PrepareForPlaying(high)));
        }
    }
}
