using System.Text.Json;
using System.Text.Json.Nodes;

namespace LoggerXmlToJson.Tests;

public class LoggerJsonTests
{
    private static readonly LoggerDefinition Sample = LoggerXmlReader.Load(LoggerXmlReaderTests.SampleXmlPath);

    private static readonly string SampleJson = LoggerJson.Serialize(Sample);

    [Fact]
    public void Serialize_StandardParameter_IsReadable()
    {
        // camelCase names, the address as a hex string, the formulas as strings, conversions nested
        // inside the parameter and each one on a line of its own.
        Assert.Contains("""
                    {
                      "id": "P901",
                      "name": "Sample Temperature",
                      "description": "P901",
                      "ecuByteIndex": 40,
                      "ecuBit": 2,
                      "target": 1,
                      "addresses": ["0x0003A7"],
                      "conversions": [
                        { "units": "F", "expression": "32+9*(x-37)/5", "format": "0", "gaugeMin": 0, "gaugeMax": 270, "gaugeStep": 45 },
                        { "units": "°C", "expression": "x-37", "format": "0", "gaugeMin": -10, "gaugeMax": 130, "gaugeStep": 0.5 }
                      ]
                    },
            """.ReplaceLineEndings("\n"), SampleJson);
    }

    [Fact]
    public void Serialize_ExtendedParameter_HasOneLinePerRom()
    {
        Assert.Contains("""
                      "ecus": [
                        { "romIds": ["A1B2C3D4E5"], "addresses": ["0xFF6A30"], "length": 4 },
                        { "romIds": ["F6G7H8I9J0", "K1L2M3N4O5", "P6Q7R8S9T0"], "addresses": ["0xFF6B40"], "length": 4 }
                      ],
            """.ReplaceLineEndings("\n"), SampleJson);
    }

    [Fact]
    public void Serialize_StartsWithFormatVersion()
    {
        Assert.StartsWith("""
            {
              "formatVersion": 1,
              "version": "9.9.9",
              "comment": [
            """.ReplaceLineEndings("\n"), SampleJson);
    }

    [Fact]
    public void Serialize_LeavesOutWhatTheXmlDoesNotHave()
    {
        JsonNode coolant = JsonNode.Parse(SampleJson)!["protocols"]![0]!["parameters"]![0]!;

        Assert.False(coolant.AsObject().ContainsKey("length"));
        Assert.False(coolant.AsObject().ContainsKey("depends"));
        Assert.DoesNotContain("null", SampleJson);
    }

    [Fact]
    public void Serialize_KeepsSpecialCharactersAsTheyAre()
    {
        LoggerDefinition definition = LoggerXmlReaderTests.LoadXml("""
            <logger><protocols><protocol id="SSM"><parameters>
              <parameter id="P1" name="Öltemperatur &amp; &quot;Druck&quot;"><conversions><conversion units="°C" expr="x&lt;128 ? x : x-256" format="0" /></conversions></parameter>
            </parameters></protocol></protocols></logger>
            """);

        string json = LoggerJson.Serialize(definition);

        Assert.Contains("""
            "name": "Öltemperatur & \"Druck\"",
            """, json);
        Assert.Contains("""
            { "units": "°C", "expression": "x<128 ? x : x-256", "format": "0" }
            """, json);
    }

    [Fact]
    public void Serialize_IsTheSameJsonAsSystemTextJsonWrites()
    {
        // The formatter only changes where the line breaks go, never the data.
        JsonNode expected = JsonSerializer.SerializeToNode(Sample, LoggerJson.Options)!;

        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(SampleJson)));
    }

    [Fact]
    public void Deserialize_ThenSerialize_GivesTheSameText()
    {
        LoggerDefinition readBack = LoggerJson.Deserialize(SampleJson);

        Assert.Equal(SampleJson, LoggerJson.Serialize(readBack));
    }

    [Fact]
    public void Deserialize_MissingRequiredId_Throws()
    {
        Assert.Throws<JsonException>(() => LoggerJson.Deserialize("""{ "protocols": [{ "baud": 4800 }] }"""));
    }
}
