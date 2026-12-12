using Microsoft.Extensions.Logging;

namespace RomTrace.RomEditor;

// Comparing with another ROM: opening it, and copying tables and cells from it.
public sealed partial class RomSession
{
    /// <param name="sentPath">The full path the page sent, or null to ask the user in the Open window.</param>
    private void OpenCompare(string? sentPath)
    {
        LoadedRom? loaded = ReadRomFromUser(sentPath, "Pick the ROM to compare with, in the Open window.");
        if (loaded is null)
        {
            return; // cancelled
        }

        string file = loaded.Rom.FileName;
        DefinitionRomId romId = loaded.Found.RomId;
        string car = RomFiles.Car(romId);
        var compare = new ComparedRom(loaded.Rom, loaded.Path, romId.XmlId ?? "", car);
        compare.WorkOutCombinedTables(_recipes);
        _compare = compare;
        _compareNumber++;
        _status = $"Comparing with {file}: {car}.";
        _logger.LogInformation("Comparing with {File}: {XmlId} from {Definition}", loaded.Rom.FileName, romId.XmlId, loaded.Found.File);
    }

    private void CopyFromCompare(RomCommand command, bool wholeTable)
    {
        RomImage rom = OpenRom();
        // A combined table isn't one of the ROM's own, so it's looked for first.
        CombinedTable? combined = FindCombined(command.Table);
        if (combined is not null)
        {
            CopyCombinedFromCompare(command, rom, combined, wholeTable);
            return;
        }

        TableDefinition table = Table(command);
        if (table.IsChecksum)
        {
            throw new InvalidOperationException(rom.WhyChecksumsArentEdited("They aren't copied."));
        }

        ComparedRom compare = CompareToCopyFrom(command);
        string otherFile = compare.Rom.FileName;
        TableDefinition theirs = compare.FindTable(table.Name)
            ?? throw new ArgumentException($"{otherFile} has no table called \"{table.Name}\".");

        EditResult result;
        if (wholeTable)
        {
            result = TableCopier.CopyTable(rom, table, compare, theirs, command.Interpolate);
        }
        else
        {
            List<int> indexes = PickedIndexes(command, "copy");
            result = TableCopier.CopySelection(rom, table, Required(command.Part, "part"), indexes, compare, theirs, command.Interpolate);
        }
        // A copy never keeps to the definition's min and max, whatever the setting says.
        _status = $"From {otherFile}: {Describe(result, limitsIgnored: true)}";
    }

    /// <summary>
    /// The ROM being compared with, for a copy from it.
    /// </summary>
    private ComparedRom CompareToCopyFrom(RomCommand command)
    {
        ComparedRom compare = _compare ?? throw new InvalidOperationException("Open a ROM to compare with first.");
        // The page decided how to copy by the ROM it was comparing with. If another ROM has
        // been opened to compare with since (in another tab), that decision may not fit it.
        if (command.CompareNumber is not null && command.CompareNumber != _compareNumber)
        {
            throw new InvalidOperationException("Another ROM was opened to compare with after this was sent, so nothing was copied.");
        }
        return compare;
    }

    /// <summary>
    /// Copies a combined table's totals from the other ROM's, by changing only this ROM's base
    /// table, so each total copied is theirs at the values typed in.
    /// </summary>
    private void CopyCombinedFromCompare(RomCommand command, RomImage rom, CombinedTable combined, bool wholeTable)
    {
        ComparedRom compare = CompareToCopyFrom(command);
        // Its axes are the base table's, and copying them there is clearer than doing it here.
        if (!wholeTable && command.Part != "cells")
        {
            throw new InvalidOperationException($"These axes are {combined.Base.Name}'s. Copy them there.");
        }
        // The totals are worked back through the parts and typed values as they are now. If
        // they changed after it was sent, the user chose to copy other totals.
        CheckCombinedNumber(command, "nothing was copied");
        CombinedTable theirs = compare.FindCombined(combined.Name)
            ?? throw new InvalidOperationException(compare.WhyItCantWorkOut(combined.Name));

        EditResult result;
        if (wholeTable)
        {
            result = TableCopier.CopyCombinedTable(rom, combined, compare, theirs, _typedValues, command.Interpolate);
        }
        else
        {
            List<int> indexes = PickedIndexes(command, "copy");
            result = TableCopier.CopyCombinedSelection(rom, combined, indexes, compare, theirs, _typedValues, command.Interpolate);
        }

        // The other parts weren't copied, so the totals only match at the values shown. The
        // sentence says so every time, with the values, as they include any box only theirs has.
        List<TypedValueInfo> typed = CombinedTableText.TypedValues(combined, _typedValues, rom.EcuKind);
        typed.AddRange(CombinedTableText.TheirOwnBoxes(combined, theirs, _typedValues, rom.EcuKind));
        string totalsMatch = typed.Count == 0 ? "the totals match theirs" : $"the totals match at {CombinedTableText.ValuesInWords(typed)}";
        string onlyTheBase = $"Only {combined.Base.Name} was changed; {totalsMatch}.";
        // A copy never keeps to the definition's min and max, whatever the setting says.
        _status = $"From {compare.Rom.FileName}: {Describe(result, afterChanged: onlyTheBase, limitsIgnored: true)}";
    }
}
