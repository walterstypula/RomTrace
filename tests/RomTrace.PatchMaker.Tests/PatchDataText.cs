namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The made-up data file that goes with the made-up ROM of these tests.
/// </summary>
internal static class PatchDataText
{
    public const string InternalId = "MADEUP01";

    public const string Good = """
        {
          "formatVersion": 1,
          "internalId": "MADEUP01",
          "romId": "0102030405",
          "processor": "SH-2E",
          "startUpPointer": { "address": "1000", "holds": "00002000" },
          "blockWrite": { "address": "3002", "holds": "2FE62FD62FC6E500E601" },
          "freeRam": { "start": "FFFF8002", "length": "0FFE" },
          "freeRom": { "start": "8002", "length": "3FFE" },
          "tables": [
            {
              "name": "Test Timing", "group": "Timing", "picked": true, "goesWith": ["Test Timing B"],
              "cells": "5000", "across": 5, "down": 3, "valueSize": 1,
              "pointers": [{ "address": "1100", "holds": "00004000", "kind": "twoAxis" }]
            },
            {
              "name": "Test Timing B", "group": "Timing", "picked": true,
              "cells": "5010", "across": 5, "down": 3, "valueSize": 1,
              "pointers": [{ "address": "1104", "holds": "0000401C", "kind": "twoAxis" }]
            },
            {
              "name": "Test Fuel", "group": "Fuel",
              "cells": "5020", "across": 1, "down": 6, "valueSize": 2,
              "pointers": [{ "address": "1108", "holds": "00004040", "kind": "oneAxis" }]
            },
            {
              "name": "Test Idle/Cruise (Warm)", "group": "Idle",
              "cells": "5030", "across": 1, "down": 1, "valueSize": 4,
              "pointers": [
                { "address": "110C", "holds": "00005030", "kind": "value" },
                { "address": "1110", "holds": "00005030", "kind": "value" }
              ]
            }
          ]
        }
        """;
}
