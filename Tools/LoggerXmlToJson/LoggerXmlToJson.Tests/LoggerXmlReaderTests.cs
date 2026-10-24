using System.Text;

namespace LoggerXmlToJson.Tests;

public class LoggerXmlReaderTests
{
    public static readonly string SampleXmlPath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.xml");

    private static readonly LoggerDefinition Sample = LoggerXmlReader.Load(SampleXmlPath);

    private static Protocol Ssm => Sample.Protocols[0];

    [Fact]
    public void Load_KeepsVersionAndHeaderComment()
    {
        Assert.Equal("9.9.9", Sample.Version);
        Assert.Equal(
            ["SAMPLE LOGGER DEFINITION FILE (VERSION 9.9.9)", "     Written by hand for LoggerXmlToJson's tests. Not real ECU data."],
            Sample.Comment);
    }

    [Fact]
    public void Load_ReadsEveryProtocol()
    {
        Assert.Equal(["SSM", "NCS"], Sample.Protocols.Select(p => p.Id));

        Assert.Equal(4800, Ssm.Baud);
        Assert.Equal(8, Ssm.DataBits);
        Assert.Equal(1, Ssm.StopBits);
        Assert.Equal(0, Ssm.Parity);
        Assert.Equal(2000, Ssm.ConnectTimeout);
        Assert.Equal(55, Ssm.SendTimeout);
        Assert.Equal("sample", Ssm.ParametersMode);
    }

    [Fact]
    public void Load_StandardParameter_HasBothConversions()
    {
        Parameter temperature = Ssm.Parameters![0];

        Assert.Equal("P901", temperature.Id);
        Assert.Equal("Sample Temperature", temperature.Name);
        Assert.Equal("P901", temperature.Description);
        Assert.Equal(40, temperature.EcuByteIndex);
        Assert.Equal(2, temperature.EcuBit);
        Assert.Equal(1, temperature.Target);
        Assert.Equal(["0x0003A7"], temperature.Addresses);
        Assert.Null(temperature.Length); // no length attribute, which means 1 byte
        Assert.Null(temperature.Depends);

        Assert.Equal(2, temperature.Conversions!.Count);
        Assert.Equal(new Conversion { Units = "F", Expression = "32+9*(x-37)/5", Format = "0", GaugeMin = 0, GaugeMax = 270, GaugeStep = 45 },
            temperature.Conversions[0]);
        Assert.Equal(new Conversion { Units = "°C", Expression = "x-37", Format = "0", GaugeMin = -10, GaugeMax = 130, GaugeStep = 0.5m },
            temperature.Conversions[1]);
    }

    [Fact]
    public void Load_AddressLengthGroupsStorageTypeAndEndian()
    {
        Parameter speed = Ssm.Parameters![1];

        Assert.Equal(["0x0003A8"], speed.Addresses); // whitespace around the address is trimmed
        Assert.Equal(2, speed.Length);
        Assert.Equal("", speed.Description); // desc="" stays an empty string
        Assert.Equal(3, speed.Target);
        Assert.Equal("0x01", speed.Group);
        Assert.Equal("0x02", speed.Subgroup);
        Assert.Equal(4, speed.GroupSize);

        Conversion conversion = Assert.Single(speed.Conversions!);
        Assert.Equal("uint16", conversion.StorageType);
        Assert.Equal("big", conversion.Endian);
    }

    [Fact]
    public void Load_SeveralAddresses_ShareLengthAndBit()
    {
        Parameter split = Ssm.Parameters![2];

        Assert.Equal(["0x000010", "0x000020"], split.Addresses);
        Assert.Equal(1, split.Length);
        Assert.Equal(3, split.Bit);
        Assert.Null(split.Conversions);
    }

    [Fact]
    public void Load_CalculatedParameter_ListsWhatItDependsOn()
    {
        Parameter calculated = Ssm.Parameters![3];

        Assert.Equal("P200", calculated.Id);
        Assert.Null(calculated.Addresses);
        Assert.Equal([new Ref { Parameter = "P902" }, new Ref { EcuParam = "E1" }], calculated.Depends);

        Conversion conversion = Assert.Single(calculated.Conversions!);
        Assert.Equal("(E1*60)/P902", conversion.Expression);
        Assert.Equal(
            [new Replacement { Value = "0", With = "Stopped" }, new Replacement { Value = "1", With = "Running" }],
            conversion.Replacements);
    }

    [Fact]
    public void Load_Switches()
    {
        Assert.Equal(
            new Switch { Id = "S1", Name = "Clutch Switch", Description = "", EcuByteIndex = 12, Byte = "0x000061", Bit = 6, Target = 1 },
            Ssm.Switches![0]);
        Assert.Equal(
            new Switch
            {
                Id = "S2", Name = "Brake Switch", Description = "Brake pedal", Byte = "0x000061", Bit = 5, Target = 3,
                Group = "0x10", Subgroup = "0x11", GroupSize = 1, StorageType = "uint8", Units = "on/off",
            },
            Ssm.Switches[1]);
    }

    [Fact]
    public void Load_TroubleCodes()
    {
        Assert.Equal(
            new DtCode { Id = "D1", Name = "P0100 Air Flow Sensor", Description = "Circuit fault", TmpAddr = "0x00008E", MemAddr = "0x0000A4", Bit = 7 },
            Assert.Single(Ssm.DtCodes!));
    }

    [Fact]
    public void Load_ExtendedParameter_HasAnAddressPerRom()
    {
        EcuParam airFlow = Assert.Single(Ssm.EcuParams!);

        Assert.Equal("E1", airFlow.Id);
        Assert.Equal("Air Flow", airFlow.Name);
        Assert.Equal("E1", airFlow.Description);
        Assert.Equal(1, airFlow.Target);
        Assert.Equal("0x20", airFlow.Group);
        Assert.Equal("0x21", airFlow.Subgroup);
        Assert.Equal(2, airFlow.GroupSize);

        Assert.Equal(2, airFlow.Ecus!.Count);
        Assert.Equal(["A1B2C3D4E5"], airFlow.Ecus[0].RomIds);
        Assert.Equal(["0xFF6A30"], airFlow.Ecus[0].Addresses);
        Assert.Equal(4, airFlow.Ecus[0].Length);

        // id="F6G7H8I9J0, K1L2M3N4O5,P6Q7R8S9T0" is three ROMs sharing one address.
        Assert.Equal(["F6G7H8I9J0", "K1L2M3N4O5", "P6Q7R8S9T0"], airFlow.Ecus[1].RomIds);
        Assert.Equal(["0xFF6B40"], airFlow.Ecus[1].Addresses);

        Assert.Equal(["g/s", "lb/min"], airFlow.Conversions!.Select(c => c.Units));
        Assert.All(airFlow.Conversions!, c => Assert.Equal("float", c.StorageType));
    }

    [Fact]
    public void Load_SecondProtocol_TransportsTimingAndDyno()
    {
        Protocol ncs = Sample.Protocols[1];

        Assert.Equal(10400, ncs.Baud);
        Assert.Equal(20, ncs.P1Max);
        Assert.Equal(55, ncs.P3Min);
        Assert.Equal(5, ncs.P4Min);
        Assert.Null(ncs.ParametersMode);
        Assert.Null(ncs.Switches); // no <switches> element

        Transport can = Assert.Single(ncs.Transports!);
        Assert.Equal("iso15765", can.Id);
        Assert.Equal("CAN", can.Name);
        Assert.Equal("CAN bus", can.Description);
        Assert.Equal(
            [
                new Module { Id = "ECU", Address = "0x7E0", Description = "Engine", Tester = "0x7E8", FastPoll = true },
                new Module { Id = "TCU", Address = "0x7E1", Description = "Transmission", Tester = "0x7E9" },
            ],
            can.Modules);

        Assert.Equal("little", Assert.Single(ncs.Parameters!).Conversions![0].Endian);

        Car car = Assert.Single(ncs.Dyno!);
        Assert.Equal("Sample Wagon", car.Type);
        Assert.Equal("1500", car.CarMass);
        Assert.Equal("0.78", car.GearRatio5);
        Assert.Null(car.GearRatio6);
        Assert.Equal("17", car.WheelSize);
    }

    [Fact]
    public void Load_UnknownAttribute_StopsWithItsLineNumber()
    {
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml("""
            <logger>
              <protocols>
                <protocol id="SSM">
                  <parameters>
                    <parameter id="P1" name="Load" colour="red">
                      <address>0x000007</address>
                    </parameter>
                  </parameters>
                </protocol>
              </protocols>
            </logger>
            """));

        Assert.StartsWith("Line 5, <parameter id=\"P1\">: Unknown attribute colour=\"red\".", error.Message);
    }

    [Fact]
    public void Load_UnknownElement_Stops()
    {
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml("""
            <logger>
              <protocols>
                <protocol id="SSM">
                  <parameters>
                    <parameter id="P1" name="Load">
                      <address>0x000007</address>
                      <notes>Something new</notes>
                    </parameter>
                  </parameters>
                </protocol>
              </protocols>
            </logger>
            """));

        Assert.StartsWith("Line 7, <notes>: Unknown element inside <parameter>.", error.Message);
    }

    [Fact]
    public void Load_UnexpectedText_Stops()
    {
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml("""
            <logger><protocols><protocol id="SSM">Hello</protocol></protocols></logger>
            """));

        Assert.Contains("Unexpected text \"Hello\"", error.Message);
    }

    [Theory]
    [InlineData("""<protocol id="SSM" baud="fast" />""", "baud=\"fast\" should be a whole number.")]
    [InlineData("""<protocol id="SSM"><parameters><parameter id="P1"><address length="2">0x1</address><conversions><conversion gauge_min="low" /></conversions></parameter></parameters></protocol>""", "gauge_min=\"low\" should be a number.")]
    [InlineData("""<protocol id="SSM"><transports><transport id="T"><module id="M" fastpoll="yes" /></transport></transports></protocol>""", "fastpoll=\"yes\" should be true or false.")]
    [InlineData("""<protocol baud="4800" />""", "The id attribute is missing.")]
    [InlineData("""<protocol id="SSM"><switches /><switches /></protocol>""", "There should be at most one <switches>, but there are 2.")]
    public void Load_BadValue_Stops(string protocolXml, string expectedProblem)
    {
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml($"<logger><protocols>{protocolXml}</protocols></logger>"));

        Assert.EndsWith(expectedProblem, error.Message);
    }

    [Fact]
    public void Load_AddressesWithDifferentLengths_Stops()
    {
        // The JSON has one "length" for all of a parameter's addresses, so these don't fit.
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml("""
            <logger><protocols><protocol id="SSM"><parameters>
              <parameter id="P1"><address length="1">0x10</address><address length="2">0x20</address></parameter>
            </parameters></protocol></protocols></logger>
            """));

        Assert.Contains("different length or bit attributes", error.Message);
    }

    [Fact]
    public void Load_NotALoggerFile_Stops()
    {
        var error = Assert.Throws<LoggerXmlException>(() => LoadXml("<roms><rom /></roms>"));

        Assert.Contains("It should start with <logger>", error.Message);
    }

    internal static LoggerDefinition LoadXml(string xml) =>
        LoggerXmlReader.Load(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
}
