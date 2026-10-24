using System.Text.Json.Nodes;

namespace LoggerXmlToJson.Tests;

public class JsonFormatterTests
{
    private static string Format(string json) => JsonFormatter.Format(JsonNode.Parse(json), LoggerJson.Options);

    [Fact]
    public void Format_FlatObject_GoesOnOneLine()
    {
        Assert.Equal("""{ "units": "C", "expression": "x-37", "ids": ["A", "B"] }""" + "\n",
            Format("""{"units":"C","expression":"x-37","ids":["A","B"]}"""));
    }

    [Fact]
    public void Format_ListOfObjects_HasOneObjectPerLine()
    {
        Assert.Equal("""
            {
              "items": [
                { "id": 1 },
                { "id": 2 }
              ],
              "empty": [],
              "none": {}
            }

            """.ReplaceLineEndings("\n"),
            Format("""{"items":[{"id":1},{"id":2}],"empty":[],"none":{}}"""));
    }

    [Fact]
    public void Format_LongFlatObject_IsSpreadOverSeveralLines()
    {
        string longText = new('x', 150);

        Assert.Equal($$"""
            {
              "a": 1,
              "b": "{{longText}}"
            }

            """.ReplaceLineEndings("\n"),
            Format($$"""{"a":1,"b":"{{longText}}"}"""));
    }

    [Fact]
    public void Format_KeepsTheData()
    {
        const string json = """{"a":[{"b":[1,2,{"c":null}]},"text with \"quotes\" and \\ backslash",-1.5e3,true]}""";

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(Format(json))));
    }
}
