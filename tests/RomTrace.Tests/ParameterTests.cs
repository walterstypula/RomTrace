using RomTrace.Core;

namespace RomTrace.Tests;

public class ParameterTests
{
    private static readonly string DefinitionsPath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json");

    [Fact]
    public void Convert_TwoByteValue_IsBigEndian()
    {
        var speed = new Parameter("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "0");

        Assert.Equal(500, speed.Convert([0x0F, 0xA0])); // 0x0FA0 = 4000, / 8
    }

    [Fact]
    public void Convert_FourByteFloat()
    {
        var floatValue = new Parameter("E101", "Test Float Value", "%", 0xFF2000, 4, true, null, "x*10", "0.00");

        Assert.Equal(15, floatValue.Convert([0x3F, 0xC0, 0x00, 0x00]), precision: 6); // 1.5f
    }

    [Fact]
    public void WhyItCantBeShown_IsNullForAGoodFormulaAndFormat()
    {
        var speed = new Parameter("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "#,##0.0");

        Assert.Null(speed.WhyItCantBeShown());
    }

    [Fact]
    public void WhyItCantBeShown_SaysWhenTheFormulaIsBad()
    {
        var bad = new Parameter("P103", "Test Speed", "rpm", 0x104, 2, false, null, "(x*60)/P902", "0");

        Assert.StartsWith("its value can't be worked out", bad.WhyItCantBeShown());
    }

    [Fact]
    public void WhyItCantBeShown_SaysWhenTheLengthIsntOneRomTraceReads()
    {
        var bad = new Parameter("P103", "Test Speed", "rpm", 0x104, 3, false, null, "x", "0");

        Assert.StartsWith("its value can't be worked out", bad.WhyItCantBeShown());
    }

    [Fact]
    public void WhyItCantBeShown_SaysWhenTheFormatIsBad()
    {
        // "D1" is for whole numbers only: formatting a double with it fails.
        var bad = new Parameter("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x", "D1");

        Assert.Equal("its format \"D1\" can't show a number with decimals", bad.WhyItCantBeShown());
    }

    [Fact]
    public void Convert_Switch_ReadsOneBit()
    {
        var testSwitch = new Parameter("S101", "Test Switch", "on/off", 0x110, 1, false, 3, "x", "0");

        Assert.Equal(1, testSwitch.Convert([0b0000_1000]));
        Assert.Equal(0, testSwitch.Convert([0b1111_0111]));
    }

    [Fact]
    public void Load_OnlyIncludesStandardParametersTheEcuSupports()
    {
        // Byte 9, bit 3 is "Test Load" in the sample file. Nothing else is supported.
        byte[] initData = new byte[48];
        initData[9] = 0b0000_1000;
        var ecu = new EcuInfo("000000", "0000000000", initData);

        List<Parameter> parameters = ParameterDatabase.Load(DefinitionsPath, ecu);

        Assert.Contains(parameters, p => p.Id == "P101");
        Assert.DoesNotContain(parameters, p => p.Id == "P102");
        Assert.DoesNotContain(parameters, p => p.Id.StartsWith('E')); // no extended parameters for an unknown ROM
    }

    [Fact]
    public void Load_EcuThatSupportsEverything_HasStandardExtendedAndSwitchParameters()
    {
        // Every "supported" bit set, and a ROM ID the sample file lists.
        byte[] initData = [0x00, 0x00, 0x00, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, .. Enumerable.Repeat((byte)0xFF, 48)];
        EcuInfo ecu = EcuInfo.FromInitResponse(initData);

        List<Parameter> parameters = ParameterDatabase.Load(DefinitionsPath, ecu);

        Parameter speed = Assert.Single(parameters, p => p.Id == "P103");
        Assert.Equal(0x104, speed.Address);
        Assert.Equal(2, speed.Length);

        Assert.Equal(2, parameters.Count(p => p.Id == "P102")); // Test Temperature in C and F
        Parameter floatValue = Assert.Single(parameters, p => p.Id == "E101"); // CCCCCCCCCC shares an entry with another ROM
        Assert.Equal(0xFF2000, floatValue.Address);
        Assert.True(floatValue.IsFloat);

        Assert.Contains(parameters, p => p.Bit is not null);
        Assert.DoesNotContain(parameters, p => p.Id == "P190"); // calculated parameters are skipped
    }

    [Fact]
    public void Load_GaugeRange_IsReadForEachUnits_AndMissingWhenNotGiven()
    {
        byte[] initData = [0x00, 0x00, 0x00, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, .. Enumerable.Repeat((byte)0xFF, 48)];

        List<Parameter> parameters = ParameterDatabase.Load(DefinitionsPath, EcuInfo.FromInitResponse(initData));

        Parameter celsius = Assert.Single(parameters, p => p.Id == "P102" && p.Units == "C");
        Assert.Equal(-50, celsius.GaugeMin);
        Assert.Equal(200, celsius.GaugeMax);
        Parameter fahrenheit = Assert.Single(parameters, p => p.Id == "P102" && p.Units == "F");
        Assert.Equal(-58, fahrenheit.GaugeMin);
        Assert.Equal(392, fahrenheit.GaugeMax);
        Parameter speed = Assert.Single(parameters, p => p.Id == "P103");
        Assert.Null(speed.GaugeMin);
        Assert.Null(speed.GaugeMax);
    }

    [Theory]
    [InlineData("uint8", null, new byte[] { 0xFE }, 254)]
    [InlineData("int8", null, new byte[] { 0xFE }, -2)]
    [InlineData("uint16", null, new byte[] { 0xFF, 0xFE }, 65534)]
    [InlineData("uint16", "little", new byte[] { 0xFE, 0xFF }, 65534)]
    [InlineData("int16", null, new byte[] { 0xFF, 0xFE }, -2)]
    [InlineData("int16", "big", new byte[] { 0xFF, 0xFE }, -2)]
    [InlineData("int16", "little", new byte[] { 0xFE, 0xFF }, -2)]
    [InlineData("uint32", "little", new byte[] { 0x00, 0x00, 0x00, 0x80 }, 2147483648)]
    [InlineData("int32", null, new byte[] { 0xFF, 0xFF, 0xFF, 0xFE }, -2)]
    [InlineData("float", "little", new byte[] { 0x00, 0x00, 0xC0, 0x3F }, 1.5)]
    [InlineData(null, null, new byte[] { 0xFF, 0xFE }, 65534)]
    public void Load_StorageTypeAndEndian_SayHowTheBytesAreRead(string? storageType, string? endian, byte[] raw, double expected)
    {
        string storageTypeJson = storageType is null ? "" : $", \"storageType\": \"{storageType}\"";
        string endianJson = endian is null ? "" : $", \"endian\": \"{endian}\"";
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""
                { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
                  { "id": "P1", "name": "Made Up", "ecuByteIndex": 8, "ecuBit": 0, "addresses": ["0x000001"], "length": {{raw.Length}},
                    "conversions": [ { "units": "u", "expression": "x", "format": "0"{{storageTypeJson}}{{endianJson}} } ] }
                ] } ] }
                """);
            byte[] initData = [0x00, 0x00, 0x00, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, .. Enumerable.Repeat((byte)0xFF, 48)];

            Parameter parameter = Assert.Single(ParameterDatabase.Load(path, EcuInfo.FromInitResponse(initData)));

            Assert.Equal(expected, parameter.Convert(raw));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_GaugeRangeThatGoesBackwards_IsIgnored()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
                  { "id": "P1", "name": "Backwards", "ecuByteIndex": 8, "ecuBit": 0, "addresses": ["0x000001"],
                    "conversions": [ { "units": "%", "expression": "x", "format": "0", "gaugeMin": 100, "gaugeMax": 0 } ] }
                ] } ] }
                """);
            byte[] initData = [0x00, 0x00, 0x00, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, .. Enumerable.Repeat((byte)0xFF, 48)];

            Parameter backwards = Assert.Single(ParameterDatabase.Load(path, EcuInfo.FromInitResponse(initData)));

            Assert.Null(backwards.GaugeMin);
            Assert.Null(backwards.GaugeMax);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_NewerFormatVersion_Throws()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "formatVersion": 2, "protocols": [] }""");

            var ex = Assert.Throws<InvalidDataException>(() => ParameterDatabase.Load(path, new SimulatedEcuConnection().ReadEcuInfo()));
            Assert.Contains("format version 2", ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadLoggableValues_HasEveryValueThatCanBeLogged_WhateverTheEcu()
    {
        List<LoggableValue> values = ParameterDatabase.LoadLoggableValues(DefinitionsPath);

        // P190 is calculated from others, so it isn't there.
        Assert.Equal(
        [
            new LoggableValue("P101", "Test Load", "%"),
            new LoggableValue("P102", "Test Temperature", "C"),
            new LoggableValue("P102", "Test Temperature", "F"),
            new LoggableValue("P103", "Test Speed", "rpm"),
            new LoggableValue("E101", "Test Float Value", "%"),
            new LoggableValue("S101", "Test Switch", "on/off"),
        ], values);
    }

    [Fact]
    public void LoadLoggableValues_LeavesOutEntriesWithNoId_AndUsesTheIdForAMissingName()
    {
        string path = Path.GetTempFileName();
        try
        {
            // A made-up file with mistakes in it: each kind of value with no ID, then with no name.
            File.WriteAllText(path, """
                { "formatVersion": 1, "protocols": [ { "id": "SSM",
                  "parameters": [
                    { "ecuByteIndex": 8, "ecuBit": 0, "addresses": ["0x000001"], "conversions": [ { "units": "%" } ] },
                    { "id": " ", "name": "Blank ID", "ecuByteIndex": 8, "ecuBit": 0, "addresses": ["0x000001"], "conversions": [ { "units": "%" } ] },
                    { "id": "P1", "ecuByteIndex": 8, "ecuBit": 0, "addresses": ["0x000001"], "conversions": [ { "units": "%" } ] } ],
                  "ecuParams": [
                    { "name": "No ID", "ecus": [ { "addresses": ["0x000002"] } ], "conversions": [ { "units": "%" } ] },
                    { "id": "E1", "name": null, "ecus": [ { "addresses": ["0x000002"] } ], "conversions": [ { "units": "%" } ] } ],
                  "switches": [
                    { "byte": "0x000003", "bit": 1 },
                    { "id": "S1", "byte": "0x000003", "bit": 1 } ]
                } ] }
                """);

            Assert.Equal(
            [
                new LoggableValue("P1", "P1", "%"),
                new LoggableValue("E1", "E1", "%"),
                new LoggableValue("S1", "S1", "on/off"),
            ], ParameterDatabase.LoadLoggableValues(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
