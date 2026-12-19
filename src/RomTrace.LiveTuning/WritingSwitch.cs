using System.Buffers.Binary;
using System.Security.Cryptography;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

/// <summary>
/// Whether changes go to the car. Turning it on takes a few turns: it's only on once the car's
/// marker holds a number of its own for this session.
/// </summary>
/// <remarks>
/// The ECU sets that number to zero when it starts, and another car has another one. So for as
/// long as the car gives this number, it's the same car and it hasn't been restarted.
/// </remarks>
internal sealed class WritingSwitch
{
    // After this many turns that went wrong it isn't turned on, and the user can try again.
    private const int MostFailedTries = 3;

    private int _failedTries;

    public bool IsOn { get; private set; }

    /// <summary>
    /// The number to write to the car's marker while writing is being turned on, otherwise null.
    /// Never zero.
    /// </summary>
    public uint? NumberToWrite { get; private set; }

    /// <summary>
    /// Why it was turned off or couldn't be turned on, or that it's being turned on. "" when
    /// there's nothing to say.
    /// </summary>
    public string Text { get; private set; } = "";

    /// <summary>
    /// Starts turning it on.
    /// </summary>
    public void Start()
    {
        NumberToWrite = RandomNumber();
        _failedTries = 0;
        Text = "Writing is being turned on: waiting for the car.";
    }

    /// <summary>
    /// The car's marker has this number now. If that's the one asked for, writing is on.
    /// </summary>
    public bool TurnOnWith(uint numberInCar)
    {
        if (NumberToWrite != numberInCar)
        {
            return false;
        }
        NumberToWrite = null;
        IsOn = true;
        Text = "";
        return true;
    }

    /// <summary>
    /// A turn that should have turned it on went wrong.
    /// </summary>
    public void TryFailed()
    {
        _failedTries++;
        if (NumberToWrite is not null && _failedTries >= MostFailedTries)
        {
            TurnOff("Writing couldn't be turned on, as the car gave no good answer or didn't take what was written. Its tables weren't changed.");
        }
    }

    /// <summary>
    /// Turns it off, or stops it being turned on. If it's off already, the text stays as it was.
    /// </summary>
    public void TurnOff(string text)
    {
        if (IsOn || NumberToWrite is not null)
        {
            IsOn = false;
            NumberToWrite = null;
            Text = text;
        }
    }

    /// <summary>
    /// Forgets why it was turned off, once that says nothing about how things are now.
    /// </summary>
    public void ClearText() => Text = "";

    /// <summary>
    /// The number, as a block to write over the last 4 bytes of the car's marker.
    /// </summary>
    public static BlockToSend BlockFor(uint number, RomPatch patch)
    {
        var bytes = new byte[PatchMarker.Size - PatchMarker.SessionNumberAt];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        uint address = patch.Ram.Start + PatchMarker.SessionNumberAt;
        return new BlockToSend(address, bytes, AllowedIn: new MemoryRange(address, (uint)bytes.Length));
    }

    private static uint RandomNumber()
    {
        uint number = 0;
        while (number == 0)
        {
            number = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        }
        return number;
    }
}
