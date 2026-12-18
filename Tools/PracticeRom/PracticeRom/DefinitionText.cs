namespace PracticeRom;

/// <summary>
/// The text of the practice ROM's definition, in RomTrace's JSON format.
/// </summary>
public static class DefinitionText
{
    // Nothing is said about checksums, as the ROM has none.
    public static string Make() => $$"""
        {
          "formatVersion": 1,
          "roms": [
            {
              "romId": { "xmlId": "{{RomLayout.RomId}}", "internalIdAddress": "{{RomLayout.IdTextAt:X}}", "internalIdString": "{{RomLayout.RomId}}", "ecuId": "{{RomLayout.RomId}}", "make": "Practice", "model": "ROM", "memModel": "SH7058", "fileSize": "{{RomLayout.RomSize / 1024}}kb" },
              "tables": [
                {
                  "type": "3D", "name": "Practice Timing", "category": "Practice", "storageType": "uint8", "endian": "big",
                  "sizeX": 5, "sizeY": 3, "storageAddress": "{{RomLayout.TimingAt:X}}",
                  "scalings": [{ "units": "degrees", "expression": "x/2-10", "toByte": "(x+10)*2", "format": "0.0", "fineIncrement": 0.5, "coarseIncrement": 2, "min": -10, "max": 50 }],
                  "description": "Made up. One byte a value, and 15 bytes long.",
                  "tables": [
                    { "type": "X Axis", "name": "Engine Load", "storageType": "float", "endian": "big", "storageAddress": "{{RomLayout.TimingLoadsAt:X}}",
                      "scalings": [{ "units": "g/rev", "expression": "x", "toByte": "x", "format": "0.00", "fineIncrement": 0.05, "coarseIncrement": 0.25 }] },
                    { "type": "Y Axis", "name": "Engine Speed", "storageType": "uint16", "endian": "big", "storageAddress": "{{RomLayout.TimingSpeedsAt:X}}",
                      "scalings": [{ "units": "rpm", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 50, "coarseIncrement": 250 }] }
                  ]
                },
                {
                  "type": "3D", "name": "Practice Fuel", "category": "Practice", "storageType": "uint16", "endian": "big",
                  "sizeX": 4, "sizeY": 3, "storageAddress": "{{RomLayout.FuelAt:X}}",
                  "scalings": [{ "units": "A/F", "expression": "x/1000", "toByte": "x*1000", "format": "0.00", "fineIncrement": 0.05, "coarseIncrement": 0.25, "min": 10, "max": 20 }],
                  "description": "Made up. Two bytes a value.",
                  "tables": [
                    { "type": "X Axis", "name": "Engine Load", "storageType": "float", "endian": "big", "storageAddress": "{{RomLayout.FuelLoadsAt:X}}",
                      "scalings": [{ "units": "g/rev", "expression": "x", "toByte": "x", "format": "0.00", "fineIncrement": 0.05, "coarseIncrement": 0.25 }] },
                    { "type": "Y Axis", "name": "Engine Speed", "storageType": "uint16", "endian": "big", "storageAddress": "{{RomLayout.FuelSpeedsAt:X}}",
                      "scalings": [{ "units": "rpm", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 50, "coarseIncrement": 250 }] }
                  ]
                },
                {
                  "type": "3D", "name": "Practice Boost", "category": "Practice", "storageType": "float", "endian": "big",
                  "sizeX": 4, "sizeY": 2, "storageAddress": "{{RomLayout.BoostAt:X}}",
                  "scalings": [{ "units": "psi", "expression": "x", "toByte": "x", "format": "0.00", "fineIncrement": 0.25, "coarseIncrement": 1, "min": 0, "max": 15 }],
                  "description": "Made up. Four bytes a value (a float).",
                  "tables": [
                    { "type": "X Axis", "name": "Engine Speed", "storageType": "uint16", "endian": "big", "storageAddress": "{{RomLayout.BoostSpeedsAt:X}}",
                      "scalings": [{ "units": "rpm", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 50, "coarseIncrement": 250 }] },
                    { "type": "Y Axis", "name": "Throttle", "storageType": "float", "endian": "big", "storageAddress": "{{RomLayout.BoostThrottlesAt:X}}",
                      "scalings": [{ "units": "%", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 1, "coarseIncrement": 10 }] }
                  ]
                },
                {
                  "type": "2D", "name": "Practice Idle", "category": "Practice", "storageType": "uint8", "endian": "big",
                  "sizeY": 4, "storageAddress": "{{RomLayout.IdleAt:X}}",
                  "scalings": [{ "units": "rpm", "expression": "x*10", "toByte": "x/10", "format": "0", "fineIncrement": 10, "coarseIncrement": 50, "min": 500, "max": 2000 }],
                  "description": "Made up. The patch doesn't cover this one.",
                  "tables": [
                    { "type": "Y Axis", "name": "Coolant Temperature", "storageType": "uint8", "endian": "big", "storageAddress": "{{RomLayout.IdleTemperaturesAt:X}}",
                      "scalings": [{ "units": "C", "expression": "x-40", "toByte": "x+40", "format": "0", "fineIncrement": 1, "coarseIncrement": 10 }] }
                  ]
                }
              ]
            }
          ]
        }
        """;
}
