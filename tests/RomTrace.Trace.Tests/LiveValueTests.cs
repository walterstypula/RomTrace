using System.Text.Json;

namespace RomTrace.Trace.Tests;

public sealed class LiveValueTests
{
    [Fact]
    public void TheOtherIdsItCouldBe_AreInItsJson()
    {
        // The page needs them to mark the tile of the value an axis follows.
        LiveValue value = new("P7", "Made Up Load", "g/rev", "1.5", 1.5) { OtherIds = ["P1"] };

        string json = JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"otherIds\":[\"P1\"]", json);
    }
}
