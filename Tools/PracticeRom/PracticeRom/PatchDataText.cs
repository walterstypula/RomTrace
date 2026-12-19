namespace PracticeRom;

/// <summary>
/// The text of the practice ROM's patch data file: what RomTrace has to know about the ROM to
/// make a patch for it.
/// </summary>
public static class PatchDataText
{
    public static string Make() => $$"""
        {
          "formatVersion": 1,
          "internalId": "{{RomLayout.RomId}}",
          "romId": "{{RomLayout.RomId}}",
          "processor": "SH-2E",
          "startUpPointer": { "address": "{{RomLayout.StartUpPointerAt:X}}", "holds": "{{RomLayout.StartUpFunctionAt:X8}}" },
          "blockWrite": { "address": "{{RomLayout.BlockWriteAt:X}}", "holds": "{{RomLayout.BlockWriteStart}}" },
          "freeRam": { "start": "{{RomLayout.RamAt:X}}", "length": "1000" },
          "freeRom": { "start": "{{RomLayout.RecordAt:X}}", "length": "4000" },
          "tables": [
            {{Table("Practice Timing", "Timing", picked: true, RomLayout.TimingAt, across: 5, down: 3, valueSize: 1, pointerNumber: 0, RomLayout.TimingDescriptionAt)}},
            {{Table("Practice Fuel", "Fuel", picked: true, RomLayout.FuelAt, across: 4, down: 3, valueSize: 2, pointerNumber: 1, RomLayout.FuelDescriptionAt)}},
            {{Table("Practice Boost", "Boost", picked: true, RomLayout.BoostAt, across: 4, down: 2, valueSize: 4, pointerNumber: 2, RomLayout.BoostDescriptionAt)}},
            {{Table("Practice Idle", "Idle", picked: false, RomLayout.IdleAt, across: 1, down: 4, valueSize: 1, pointerNumber: 3, RomLayout.IdleDescriptionAt)}}
          ]
        }
        """;

    private static string Table(string name, string group, bool picked, int cells, int across, int down, int valueSize, int pointerNumber, int description)
    {
        int pointer = RomLayout.PointersAt + pointerNumber * 4;
        string kind = across == 1 ? "oneAxis" : "twoAxis";
        return $$"""
            {
                  "name": "{{name}}", "group": "{{group}}", "picked": {{(picked ? "true" : "false")}},
                  "cells": "{{cells:X}}", "across": {{across}}, "down": {{down}}, "valueSize": {{valueSize}},
                  "pointers": [{ "address": "{{pointer:X}}", "holds": "{{description:X8}}", "kind": "{{kind}}" }]
                }
            """;
    }
}
