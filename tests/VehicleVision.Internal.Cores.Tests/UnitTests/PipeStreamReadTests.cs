// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using System.Threading.Tasks;
using VehicleVision.Internal.Cores.Basic;
using Xunit;

namespace VehicleVision.Internal.Cores.Tests;

public class PipeStreamReadTests : IClassFixture<CoresLibUnitTestFixtureInstance>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyReadWaitsForReadinessWithoutConsumingData(bool buffered)
    {
        var pair = new PipeStreamPair();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var token = timeout.Token;
        try
        {
            byte[] payload = [17, 42];
            if (buffered) await pair.StreamA.SendAsync(payload, token);
            var read = pair.StreamB.ReadAsync(Memory<byte>.Empty, token);
            if (!buffered)
            {
                Assert.False(read.IsCompleted);
                await pair.StreamA.SendAsync(payload, token);
            }
            Assert.Equal(0, await read);
            Assert.Equal(0, await pair.StreamB.ReadAsync(payload, 1, 0, token));
            Assert.True((await pair.StreamB.ReceiveAsync(0, token)).IsEmpty);
            var result = new byte[payload.Length];
            await pair.StreamB.ReceiveAllAsync(result, token);
            Assert.Equal(payload, result);
        }
        finally
        {
            await pair.ReleaseAsync();
            await pair.ReleaseAsync();
        }
    }

    [Fact]
    public async Task EmptyReadStillObservesCancellation()
    {
        var pair = new PipeStreamPair();
        using var stop = new CancellationTokenSource();
        try
        {
            var read = pair.StreamB.ReadAsync(Memory<byte>.Empty, stop.Token).AsTask();
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            await pair.ReleaseAsync();
            await pair.ReleaseAsync();
        }
    }
}
