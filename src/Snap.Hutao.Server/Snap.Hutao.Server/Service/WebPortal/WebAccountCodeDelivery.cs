// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using StackExchange.Redis;
using System.Threading.Channels;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebAccountCodeDelivery : BackgroundService
{
    internal const int Capacity = 64;

    private readonly Channel<Delivery> queue = Channel.CreateBounded<Delivery>(Capacity);
    private readonly SemaphoreSlim slots = new(Capacity, Capacity);
    private readonly WebAccountCodeStore store;
    private readonly IWebAccountCodeMailer mailer;
    private readonly ILogger<WebAccountCodeDelivery> logger;

    public WebAccountCodeDelivery(WebAccountCodeStore store, IWebAccountCodeMailer mailer, ILogger<WebAccountCodeDelivery> logger)
    {
        this.store = store;
        this.mailer = mailer;
        this.logger = logger;
    }

    internal async Task<int?> QueueAsync(WebAccountCodePurpose purpose, string normalizedEmail, string ip,
        string? address, string code, string scope, string requestId, bool chinese)
    {
        if (!slots.Wait(0))
        {
            return null;
        }

        bool queued = false;
        try
        {
            int retryAfter = await store.ReserveAsync(purpose, normalizedEmail, ip, scope, requestId, code).ConfigureAwait(false);
            if (retryAfter > 0)
            {
                return retryAfter;
            }

            await queue.Writer.WriteAsync(new(address, code, scope, requestId, purpose, chinese)).ConfigureAwait(false);
            queued = true;
            return 0;
        }
        finally
        {
            if (!queued)
            {
                slots.Release();
            }
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Parallel.ForEachAsync(queue.Reader.ReadAllAsync(stoppingToken), new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = stoppingToken,
        }, SendAsync);
    }

    private async ValueTask SendAsync(Delivery delivery, CancellationToken stoppingToken)
    {
        slots.Release();
        if (delivery.Address is null)
        {
            return;
        }

        try
        {
            if (!await store.IsCurrentAsync(delivery.Scope, delivery.RequestId).ConfigureAwait(false))
            {
                return;
            }

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            await mailer.SendWebAccountCodeAsync(delivery.Address, delivery.Code, delivery.Purpose, delivery.Chinese, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogWarning("Web account code delivery failed ({ExceptionType})", exception.GetType().Name);
            try
            {
                await store.CancelAsync(delivery.RequestId).ConfigureAwait(false);
            }
            catch (RedisException)
            {
                logger.LogWarning("Could not cancel an undelivered web account code.");
            }
        }
    }

    private sealed record Delivery(string? Address, string Code, string Scope, string RequestId, WebAccountCodePurpose Purpose, bool Chinese);
}
