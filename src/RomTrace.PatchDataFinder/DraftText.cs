using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.PatchMaker;
using RomTrace.PatchRecord;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// Writes a draft as the text of a patch data file. Addresses, lengths and bytes are hex text.
/// </summary>
public static class DraftText
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,

        // Keeps a name like "Rich & Lean" as it is, not as "Rich \u0026 Lean". It's a file for
        // people to read, and never becomes part of a web page.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <param name="draft">one with nothing missing</param>
    /// <param name="toCheck">what has to be checked by hand; the user is reminded of it for as long as it's in the file</param>
    public static string Make(Draft draft, string internalId, string romId, IReadOnlyList<string> toCheck)
    {
        // The names are what the file's properties are called.
        var file = new
        {
            FormatVersion = 1,
            InternalId = internalId,
            RomId = romId,
            Processor = "SH-2E",
            StartUpPointer = new { Address = Hex(draft.StartUpPointer!.Address), Holds = Pointer(draft.StartUpPointer.Holds) },
            BlockWrite = new { Address = Hex(draft.BlockWrite!.Address), Holds = Convert.ToHexString(draft.BlockWrite.Holds) },
            FreeRam = Range(draft.FreeRam!),
            FreeRom = Range(draft.FreeRom!),
            Tables = draft.Tables.Tables.Select(Table),
            ToCheck = toCheck,
        };
        return JsonSerializer.Serialize(file, Options);
    }

    /// <summary>
    /// The text of a patch data file with nothing left to check. All else in it stays, also what the
    /// user changed by hand.
    /// </summary>
    /// <param name="text">a file that has been read without a problem</param>
    public static string WithoutToCheck(string text)
    {
        JsonObject file = JsonNode.Parse(text)!.AsObject();
        file.Remove("toCheck");
        return file.ToJsonString(Options);
    }

    private static object Range(MemoryRange range) => new { Start = Hex(range.Start), Length = Hex(range.Length) };

    private static object Table(PatchableTable table) => new
    {
        table.Name,
        table.Group,
        table.Picked,
        table.GoesWith,
        Cells = Hex(table.Cells),
        table.Across,
        table.Down,
        table.ValueSize,
        Pointers = table.Pointers.Select(pointer => new
        {
            Address = Hex(pointer.Address),
            Holds = Pointer(pointer.Holds),
            Kind = KindText(pointer.Kind),
        }),
    };

    private static string KindText(TablePointerKind kind) => kind switch
    {
        TablePointerKind.OneAxis => "oneAxis",
        TablePointerKind.TwoAxis => "twoAxis",
        _ => "value",
    };

    private static string Hex(uint number) => number.ToString("X");

    private static string Pointer(uint address) => address.ToString("X8");
}
