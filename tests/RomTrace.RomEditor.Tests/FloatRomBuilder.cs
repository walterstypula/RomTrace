using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Builds a made-up ROM of tables and axes stored as floats, each in its own place.
/// </summary>
internal sealed class FloatRomBuilder
{
    private static readonly StorageType Float = StorageType.Parse("float", "big");
    private readonly byte[] _bytes = new byte[4096];
    private readonly List<TableDefinition> _tables = [];
    private int _next;

    public Axis Axis(string name, string? logParam, string units, params double[] values) =>
        new(name, logParam, units, Floats(units, values), Labels: null);

    // An axis shown with a format of its own, like "0" for whole numbers.
    public Axis AxisShownAs(string name, string units, string format, params double[] values) =>
        new(name, null, units, Floats(units, values, format), Labels: null);

    public Axis Labels(string name, string? logParam, string units, params string[] labels) =>
        new(name, logParam, units, Values: null, labels);

    // A table of one value, with no axes.
    public void Table(string name, double value) => Table(name, 1, 1, [value]);

    public void Table(string name, int sizeX, int sizeY, double[] cells, Axis? across = null, Axis? down = null)
    {
        _tables.Add(new TableDefinition
        {
            Name = name,
            Category = "Made Up",
            Kind = sizeY > 1 ? TableKind.Table3D : TableKind.Table2D,
            SizeX = sizeX,
            SizeY = sizeY,
            Cells = Floats("degrees", cells),
            XAxis = across,
            YAxis = down,
        });
    }

    // A table added so far, to make another from it, such as one stored in the same bytes.
    public TableDefinition Get(string name) => _tables.Single(t => t.Name == name);

    // Adds a table made elsewhere, stored wherever it says.
    public void Add(TableDefinition table) => _tables.Add(table);

    public RomImage Build() => new ThirtyTwoBitRom("parts.bin", _bytes, _tables);

    private StoredValues Floats(string units, double[] values, string format = "0.00")
    {
        var stored = new StoredValues(_next, values.Length, Float, new Scaling(units, "x", "x", format, 0.01, 0.1));
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleBigEndian(_bytes.AsSpan(stored.AddressOf(i)), (float)values[i]);
        }
        _next = stored.Address + stored.ByteCount;
        return stored;
    }
}
