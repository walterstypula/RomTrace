using RomTrace.Core;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

internal enum TurnKind
{
    ReadPiece,
    SendCells,
    SendSessionNumber, // the number that says it's still the same car
    CheckMarker,
}

/// <summary>
/// What one turn on the ECU connection is for. Every turn starts with reading the marker, so
/// whatever comes after it is known to be about a car with this ROM's patch.
/// </summary>
/// <param name="Piece">what to read along with the marker, or null</param>
/// <param name="TimesForgotten">how often the car had been forgotten when the turn started</param>
internal sealed record LiveTurn(TurnKind Kind, RomPatch Patch, PieceToRead? Piece, int TimesForgotten)
{
    /// <summary>
    /// Asks the car for the marker and the piece, in one request.
    /// </summary>
    /// <exception cref="InvalidDataException">the answer hasn't the right length</exception>
    public byte[] Read(IEcuConnection ecu)
    {
        var addresses = new List<int>();
        AddAddresses(addresses, Patch.Ram.Start, PatchMarker.Size);
        if (Piece is not null)
        {
            AddAddresses(addresses, Piece.Address, Piece.Length);
        }

        byte[] answer = ecu.ReadAddresses(addresses);
        if (answer.Length != addresses.Count)
        {
            throw new InvalidDataException($"The ECU gave {answer.Length} bytes, not {addresses.Count}.");
        }
        return answer;
    }

    private static void AddAddresses(List<int> addresses, uint start, int count)
    {
        for (uint i = 0; i < count; i++)
        {
            addresses.Add(EcuMemory.AddressToSend(start + i));
        }
    }
}
