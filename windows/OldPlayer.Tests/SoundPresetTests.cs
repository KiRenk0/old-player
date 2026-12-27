using System.Text.Json.Nodes;
using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

public class SoundPresetTests
{
    [Fact]
    public void Presets_are_read_as_on_the_other_ports()
    {
        var data = JsonNode.Parse(File.ReadAllText(Path.Combine(EffectTests.Find("shared"), "testdata", "sound-presets.json")))!;
        var presets = SoundPreset.Read(data["stored"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(data["read"], JsonNode.Parse(SoundPreset.Write(presets))), SoundPreset.Write(presets));
        Assert.True(JsonNode.DeepEquals(data["read"], JsonNode.Parse(SoundPreset.Write(SoundPreset.Read(SoundPreset.Write(presets))))));
        Assert.Empty(SoundPreset.Read(""));
        Assert.Empty(SoundPreset.Read("{}"));
        Assert.True(presets[1].Matches(SoundPreset.Plain("another name")));
        Assert.False(presets[0].Matches(presets[1]));
    }
}
