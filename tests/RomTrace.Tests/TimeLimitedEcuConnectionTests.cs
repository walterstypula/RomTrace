using Microsoft.Extensions.Logging.Abstractions;
using RomTrace.Core;

namespace RomTrace.Tests;

public sealed class TimeLimitedEcuConnectionTests
{
    // Long enough that a busy computer running the tests doesn't reach it by itself.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongTime = TimeSpan.FromSeconds(10);

    private readonly StuckCable _cable = new();
    private readonly TimeLimitedEcuConnection _connection = new("Test cable", LongestWait, NullLogger.Instance);

    [Fact]
    public void ADriverThatAnswers_WorksAsWithoutALimit()
    {
        _connection.Open(_cable.Open);

        Assert.Equal(new SimulatedEcuConnection().ReadEcuInfo().RomId, _connection.ReadEcuInfo().RomId);
        Assert.Equal(3, _connection.ReadAddresses([1, 2, 3]).Length);
        Assert.Equal([7, 8], _connection.WriteBlock(0x100, [7, 8]));
        _connection.StartFastPolling([1, 2]);
        Assert.Equal(2, _connection.ReadNextFastPoll().Length);
        _connection.StopFastPolling();
        Assert.False(_connection.IsClosed);

        _connection.Dispose();

        Assert.True(_cable.Closed.IsSet);
        Assert.True(_connection.IsClosed);
        _connection.Dispose(); // a second time does nothing
        Assert.Throws<ObjectDisposedException>(() => _connection.ReadEcuInfo());
    }

    [Fact]
    public void WhatTheConnectionThrows_IsThrownAsItIs_AndItCarriesOn()
    {
        _connection.Open(_cable.Open);

        // The reader tells a bad answer from a lost connection by the type.
        Assert.Throws<InvalidOperationException>(() => _connection.ReadNextFastPoll());

        Assert.Single(_connection.ReadAddresses([1]));
        _connection.Dispose();
    }

    [Fact]
    public void FailingToOpen_ClosesIt()
    {
        var error = Assert.Throws<UnauthorizedAccessException>(() =>
            _connection.Open(() => throw new UnauthorizedAccessException("In use.")));

        Assert.Equal("In use.", error.Message);
        Assert.True(_connection.IsClosed);
    }

    [Fact]
    public void AStuckCall_Fails_AndSoDoesEveryCallAfterIt_AtOnce()
    {
        _connection.Open(_cable.Open);
        _cable.GetStuck();

        var error = Assert.Throws<IOException>(() => _connection.ReadAddresses([1]));

        Assert.Contains("Test cable", error.Message);
        Assert.Throws<IOException>(() => _connection.WriteBlock(0x100, [1]));
        _connection.Dispose(); // doesn't wait, and doesn't throw
        Assert.False(_connection.IsClosed); // the driver is still busy, so it mustn't be closed yet
        Assert.False(_cable.Closed.IsSet);

        _cable.LetGo();

        Assert.True(_cable.Closed.Wait(LongTime));
        Assert.True(SpinWait.SpinUntil(() => _connection.IsClosed, LongTime));
        Assert.Equal(0, _cable.Writes); // what was asked after giving up is never sent
    }

    [Fact]
    public void AWriteThatComesBackLate_WasSentOnlyOnce()
    {
        _connection.Open(_cable.Open);
        _cable.GetStuck();
        Assert.Throws<IOException>(() => _connection.WriteBlock(0x100, [1]));

        _cable.LetGo();

        Assert.True(_cable.Closed.Wait(LongTime));
        Assert.Equal(1, _cable.Writes);
    }

    [Fact]
    public void OpeningThatComesBackLate_IsClosedAgain()
    {
        _cable.GetStuck();
        Assert.Throws<IOException>(() => _connection.Open(_cable.Open));
        Assert.False(_connection.IsClosed);

        _cable.LetGo();

        Assert.True(_cable.Closed.Wait(LongTime));
    }

    [Fact]
    public void ClosingThatGetsStuck_Fails_AndIsFinishedWhenTheDriverComesBack()
    {
        _connection.Open(_cable.Open);
        _cable.StuckWhenClosing = true;

        Assert.Throws<IOException>(_connection.Dispose);
        Assert.False(_connection.IsClosed);

        _cable.LetGo();

        Assert.True(SpinWait.SpinUntil(() => _connection.IsClosed, LongTime));
    }
}
