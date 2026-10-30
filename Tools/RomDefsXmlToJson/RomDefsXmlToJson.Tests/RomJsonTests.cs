namespace RomDefsXmlToJson.Tests;

public class RomJsonTests
{
    private static readonly RomDefinition Sample = RomXmlReader.Load(RomXmlReaderTests.SampleXmlPath);

    [Fact]
    public void Serialize_ThenDeserialize_GivesTheSameDefinition()
    {
        RomDefinition again = RomJson.Deserialize(RomJson.Serialize(Sample));

        // Records compare lists by reference, so compare the JSON instead.
        Assert.Equal(RomJson.Serialize(Sample), RomJson.Serialize(again));
        Assert.Equal(Sample.Roms[1].Tables[0].Description, again.Roms[1].Tables[0].Description);
    }

    [Fact]
    public void Serialize_UsesCamelCase_LeavesOutMissingThings_AndKeepsTextAsWritten()
    {
        string json = RomJson.Serialize(Sample);

        Assert.StartsWith("{\n  \"formatVersion\": 1,\n  \"roms\": [", json);
        Assert.Contains("\"internalIdAddress\": \"2000\"", json);
        Assert.Contains("\"storageAddress\": \"0xe0\"", json);
        Assert.Contains("\"name\": \"Sample Timing \"", json);
        Assert.Contains("\"toByte\": \"(x+20)/.3515625\"", json);
        Assert.Contains("\"fineIncrement\": 0.35", json);
        Assert.Contains("\"beforeRam\": true", json);
        Assert.Contains("° in it.", json);
        Assert.DoesNotContain("null", json);
    }

    [Fact]
    public void Serialize_PutsSmallThingsOnOneLine()
    {
        string json = RomJson.Serialize(Sample);

        Assert.Contains("\"data\": [\"Low\", \"High\"]", json);
        Assert.Contains("{ \"name\": \"on\", \"data\": \"00 01\" }", json);
    }
}
