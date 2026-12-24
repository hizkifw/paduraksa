using Microsoft.EntityFrameworkCore;
using Paduraksa.Application.Notifications;
using Paduraksa.Core.Model;
using Paduraksa.Data.Notifications;
using Paduraksa.Tests.Data.Config;
using static Paduraksa.Tests.Data.Config.TestConfigDatabase;

namespace Paduraksa.Tests.Data.Notifications;

/// <summary>The outbox's storage: routing, retention, and the query plans of the statements the worker, the history and retention run.</summary>
public sealed class NotificationOutboxTests : OutboxTestBase
{
    private NotificationOutbox Outbox(PlanCapture? capture = null) =>
        new(capture is null ? Db.Factory : new CapturingFactory(Db, capture), new NotificationStats());

    private static BufferedEvent Buffered(NotificationEventKind kind, DateTimeOffset at, string title = "t") =>
        new(NotificationEventId.New(), Event(kind, title), at);

    [Fact]
    public async Task ARecountCannotOverwriteAConcurrentDeliveryDrop()
    {
        var channel = await AddChannel();
        _ = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        NotificationStats stats = new();
        NotificationOutbox outbox = new(Db.Factory, stats);
        await outbox.RefreshPendingAsync(Ct);
        Assert.Equal(1, stats.Pending);

        var snapshot = stats.BeginRecount();
        Assert.NotNull(snapshot);
        _ = await outbox.DropPendingAsync(channel, NotificationChannelKind.Webhook, NotificationOutbox.ChannelPaused, T0, Ct);
        stats.FinishRecount(snapshot.Value, 1);
        Assert.Equal(0, stats.Pending);

        using (stats.BeginPendingWrite())
        {
            Assert.Null(stats.BeginRecount());
        }

        _ = await LeftBehind(channel, TimeSpan.Zero);
        await outbox.RefreshPendingAsync(Ct);
        Assert.Equal(1, stats.Pending);
    }

    [Fact]
    public async Task EachEventGetsOneDeliveryPerEnabledSubscribedChannelAndAnEventNobodyWantsIsStillStored()
    {
        var down = await AddChannel(NotificationChannelKind.Webhook, true, NotificationEventKind.UpstreamDown);
        var both = await AddChannel(NotificationChannelKind.Ntfy, true, NotificationEventKind.UpstreamDown, NotificationEventKind.CertificateExpiring);
        _ = await AddChannel(NotificationChannelKind.Discord, false, NotificationEventKind.UpstreamDown);
        _ = await AddChannel(NotificationChannelKind.Gotify, true, NotificationEventKind.SignInLockout);
        var outbox = Outbox();

        var touched = await outbox.StoreAsync(
            [Buffered(NotificationEventKind.UpstreamDown, T0), Buffered(NotificationEventKind.CertificateExpiring, T0), Buffered(NotificationEventKind.AcmeRenewalRecovered, T0)],
            Ct);

        Assert.Equal(new[] { down, both }.Order(), touched.Order());
        var events = await Events();
        var deliveries = await Deliveries();
        Assert.Equal(3, events.Count);
        Assert.Equal(3, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal(NotificationDeliveryState.Pending, d.State));
        var none = events.Single(e => e.Kind == NotificationEventKind.AcmeRenewalRecovered);
        Assert.DoesNotContain(deliveries, d => d.EventId == none.Id);
        Assert.Equal(new[] { down, both }.Order(), deliveries.Where(d => d.EventId == events.Single(e => e.Kind == NotificationEventKind.UpstreamDown).Id).Select(d => d.ChannelId).Order());
        Assert.Equal("ups_1", events[0].Subject);
        Assert.Equal("""[["upstreamId","ups_1"]]""", events[0].Data);
    }

    [Fact]
    public async Task RetentionDeletesOldFinishedEventsWithTheirDeliveriesAndKeepsWhatIsNewOrStillPending()
    {
        var channel = await AddChannel();
        var old = TimeSpan.FromDays(20);
        var (finishedEvent, finished) = await LeftBehind(channel, old, title: "sent long ago");
        var (failedEvent, failed) = await LeftBehind(channel, old, title: "failed long ago");
        var (droppedEvent, dropped) = await LeftBehind(channel, old, title: "dropped long ago");
        var (pendingEvent, _) = await LeftBehind(channel, old, title: "still pending");
        var (recentEvent, recent) = await LeftBehind(channel, TimeSpan.FromDays(2), title: "recent");
        await Settle(finished, NotificationDeliveryState.Sent);
        await Settle(failed, NotificationDeliveryState.Failed);
        await Settle(dropped, NotificationDeliveryState.Dropped);
        await Settle(recent, NotificationDeliveryState.Sent);
        // An old event that nothing was subscribed to has no delivery at all.
        await using (var context = Db.NewContext())
        {
            context.NotificationEvents.Add(new NotificationEventRow { Id = NotificationEventId.New(), Kind = NotificationEventKind.UpstreamUp, Title = "nobody", Body = "b", OccurredAt = T0 - old, CreatedAt = T0 - old });
            await context.SaveChangesAsync(Ct);
        }

        var removed = await Outbox().PruneAsync(T0.AddDays(-14), batch: 500, Ct);

        Assert.Equal(4, removed);
        Assert.Equal(new[] { pendingEvent, recentEvent }.Order(), (await Events()).Select(e => e.Id).Order());
        Assert.DoesNotContain(await Deliveries(), d => d.EventId == finishedEvent || d.EventId == failedEvent || d.EventId == droppedEvent);
        Assert.Equal(2, (await Deliveries()).Count);
    }

    [Fact]
    public async Task RetentionWorksInShortBatchesAndTheDispatcherRunsItOnItsOwnClockAndRetention()
    {
        var channel = await AddChannel();
        List<NotificationDeliveryId> all = [];
        for (var i = 0; i < 7; i++)
        {
            all.Add((await LeftBehind(channel, TimeSpan.FromDays(10), title: $"old {i}")).Delivery);
        }

        _ = await LeftBehind(channel, TimeSpan.FromHours(1), title: "fresh");
        foreach (var id in all)
        {
            await Settle(id, NotificationDeliveryState.Sent);
        }

        var dispatcher = Dispatcher(Options(retention: TimeSpan.FromDays(7), pruneBatch: 3, maxAge: TimeSpan.FromDays(30)));
        var removed = await dispatcher.PruneAsync(Ct);

        Assert.Equal(7, removed);
        Assert.Equal(["fresh"], (await Events()).Select(e => e.Title));
    }

    [Fact]
    public async Task ADeliveryRetriedBetweenThePruneChoosingAndDeletingItsEventSurvivesWithItsEvent()
    {
        var channel = await AddChannel();
        var (keptEvent, retried) = await LeftBehind(channel, TimeSpan.FromDays(20), title: "retried meanwhile");
        var (goneEvent, _) = await LeftBehind(channel, TimeSpan.FromDays(20), title: "really old");
        foreach (var row in await Deliveries())
        {
            await Settle(row.Id, NotificationDeliveryState.Failed);
        }

        var outbox = Outbox();
        // The prune has chosen both events (no delivery of either is pending); a person sends the first one's delivery again before it deletes.
        outbox.AfterPruneSelection = async () =>
        {
            await using var context = Db.NewContext();
            _ = await context.NotificationDeliveries.Where(d => d.Id == retried).ExecuteUpdateAsync(s => s.SetProperty(d => d.State, NotificationDeliveryState.Pending), Ct);
        };

        var removed = await outbox.PruneAsync(T0.AddDays(-14), 100, Ct);

        Assert.Equal(1, removed);
        Assert.Equal(keptEvent, Assert.Single(await Events()).Id);
        var survivor = Assert.Single(await Deliveries());
        Assert.Equal((retried, NotificationDeliveryState.Pending), (survivor.Id, survivor.State));
        Assert.DoesNotContain(await Events(), e => e.Id == goneEvent);
    }

    [Fact]
    public async Task APendingDeliveryWhoseEventIsGoneIsDroppedAtClaimNotLeftToBeFoundEveryPass()
    {
        var channel = await AddChannel();
        var (eventId, delivery) = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        // Foreign keys are off on this connection only: this is the state retention must never leave, made on purpose.
        await Db.ExecuteAsync($"PRAGMA foreign_keys = OFF; DELETE FROM NotificationEvents WHERE Id = {eventId.Value}; PRAGMA foreign_keys = ON");
        NotificationStats stats = new();
        NotificationOutbox outbox = new(Db.Factory, stats);

        var groups = await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0 - TimeSpan.FromHours(1), 100, Ct);

        Assert.Empty(groups);
        var row = Assert.Single(await Deliveries());
        Assert.Equal((delivery, NotificationDeliveryState.Dropped, "The event is gone."), (row.Id, row.State, row.LastError));
        Assert.Equal(1, stats.Ended(NotificationChannelKind.Webhook, NotificationDeliveryState.Dropped));
        Assert.Empty(await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0 - TimeSpan.FromHours(1), 100, Ct));
    }

    [Fact]
    public async Task ARowThatHasBeenDueForLongerThanTheMaximumAgeIsExpiredAtClaimWhileAManuallyRetriedOldEventIsNot()
    {
        var channel = await AddChannel();
        var (_, stale) = await LeftBehind(channel, TimeSpan.FromHours(3), title: "stale");
        var (_, retried) = await LeftBehind(channel, TimeSpan.FromDays(3), NotificationEventKind.SignInNewAddress, "old event sent again on purpose", nextAttemptAt: T0.AddMinutes(-1));
        var (_, fresh) = await LeftBehind(channel, TimeSpan.FromMinutes(5), NotificationEventKind.SignInNewAddress, "fresh");
        NotificationStats stats = new();
        NotificationOutbox outbox = new(Db.Factory, stats);

        var groups = await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0 - TimeSpan.FromHours(1), 100, Ct);

        Assert.Equal(["fresh", "old event sent again on purpose"], groups.Select(g => g.Message.Title).Order());
        var rows = (await Deliveries()).ToDictionary(d => d.Id);
        Assert.Equal((NotificationDeliveryState.Expired, "Not sent: it was older than the maximum delivery age."), (rows[stale].State, rows[stale].LastError));
        Assert.Equal(NotificationDeliveryState.Pending, rows[retried].State);
        Assert.Equal(NotificationDeliveryState.Pending, rows[fresh].State);
        Assert.Equal(1, stats.Ended(NotificationChannelKind.Webhook, NotificationDeliveryState.Expired));
    }

    [Fact]
    public async Task TheWorkersStatementsAreIndexSeeksNotScansOfTheDeliveries()
    {
        var channel = await AddChannel();
        _ = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        PlanCapture capture = new();
        var outbox = Outbox(capture);

        _ = await outbox.RetryWaitingUntilAsync(channel, T0, Ct);
        var groups = await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0 - TimeSpan.FromHours(1), 100, Ct);
        var group = Assert.Single(groups);
        _ = await outbox.RecordAsync(group, NotificationDeliveryState.Sent, null, T0, null, Ct);

        var statements = capture.Statements;
        File.WriteAllText("/tmp/plans1.txt", string.Join("\n----\n", statements.Select(x => x.Sql + "\n=> " + x.Plan)));
        Assert.NotEmpty(statements);
        foreach (var (sql, plan) in statements)
        {
            Assert.DoesNotContain("SCAN NotificationDeliveries", plan, StringComparison.Ordinal);
            Assert.DoesNotContain("TEMP B-TREE", plan, StringComparison.Ordinal);
            Assert.DoesNotContain("SCAN NotificationEvents", plan, StringComparison.Ordinal);
            Assert.True(plan.Contains("INDEX", StringComparison.Ordinal) || plan.Contains("PRIMARY KEY", StringComparison.Ordinal), $"{sql}\n{plan}");
        }

        Assert.Contains(statements, s => s.Plan.Contains("IX_NotificationDeliveries_ChannelId_State_NextAttemptAt (ChannelId=? AND State=? AND NextAttemptAt>?)", StringComparison.Ordinal));
        Assert.Contains(statements, s => s.Plan.Contains("IX_NotificationDeliveries_ChannelId_State_NextAttemptAt (ChannelId=? AND State=? AND NextAttemptAt<?)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRecoveryOfAStartAndRetentionSeekTheIndexesToo()
    {
        var channel = await AddChannel();
        var (_, delivery) = await LeftBehind(channel, TimeSpan.FromDays(20));
        await Settle(delivery, NotificationDeliveryState.Sent);
        _ = await LeftBehind(channel, TimeSpan.FromHours(2));
        PlanCapture capture = new();
        var outbox = Outbox(capture);

        _ = await outbox.RecoverAsync(T0 - TimeSpan.FromHours(1), T0, Ct);
        _ = await outbox.PruneAsync(T0.AddDays(-14), 100, Ct);

        // The one statement that has to look at every pending row (deliveries whose channel is gone) is the only scan, and runs once a start.
        foreach (var (sql, plan) in capture.Statements.Where(s => !s.Sql.Contains("NOT EXISTS", StringComparison.Ordinal) || s.Sql.Contains("\"EventId\"", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain("SCAN NotificationEvents", plan, StringComparison.Ordinal);
            if (sql.Contains("\"NotificationEvents\"", StringComparison.Ordinal) && sql.Contains("CreatedAt\" <", StringComparison.Ordinal) && sql.Contains("ORDER BY", StringComparison.Ordinal))
            {
                Assert.Contains("IX_NotificationEvents_CreatedAt", plan, StringComparison.Ordinal);
                Assert.DoesNotContain("TEMP B-TREE", plan, StringComparison.Ordinal);
            }
        }

        File.WriteAllText("/tmp/plans2.txt", string.Join("\n----\n", capture.Statements.Select(x => x.Sql + "\n=> " + x.Plan)));
        Assert.Contains(capture.Statements, s => s.Plan.Contains("IX_NotificationDeliveries_EventId_ChannelId", StringComparison.Ordinal));
        Assert.Contains(capture.Statements, s => s.Sql.StartsWith("DELETE FROM \"NotificationDeliveries\"", StringComparison.Ordinal) && s.Plan.Contains("IX_NotificationDeliveries_EventId_ChannelId", StringComparison.Ordinal));
    }

    private async Task Settle(NotificationDeliveryId id, NotificationDeliveryState state)
    {
        await using var context = Db.NewContext();
        _ = await context.NotificationDeliveries.Where(d => d.Id == id).ExecuteUpdateAsync(s => s.SetProperty(d => d.State, state), Ct);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ARetriedDigestKeepsItsEntireMembershipWhenNewArrivalsFillTheClaim(int retryLimit)
    {
        var channel = await AddChannel();
        var outbox = Outbox();
        _ = await LeftBehind(channel, TimeSpan.FromMinutes(2));
        _ = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        var digest = Assert.Single(await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0.AddHours(-1), 2, Ct));
        Assert.Equal(2, digest.Rows.Count);
        _ = await outbox.RecordAsync(digest, NotificationDeliveryState.Pending, "retry", T0, T0.AddSeconds(15), Ct);
        _ = await LeftBehind(channel, TimeSpan.Zero, nextAttemptAt: T0.AddSeconds(5));
        var retry = Assert.Single(await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0.AddSeconds(15), T0.AddHours(-1), retryLimit, Ct));
        Assert.Equal(digest.EventId, retry.EventId);
        Assert.Equal(digest.Rows, retry.Rows);
        Assert.Equal(digest.Message.Body, retry.Message.Body);
        _ = await outbox.RecordAsync(retry, NotificationDeliveryState.Sent, null, T0.AddSeconds(15), null, Ct);
        var fresh = Assert.Single(await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0.AddSeconds(15), T0.AddHours(-1), 2, Ct));
        Assert.NotEqual(digest.EventId, fresh.EventId);
    }

    [Fact]
    public async Task AFreshDeliveryKeepsItsBudgetBesideASingletonOnItsLastRetry()
    {
        var channel = await AddChannel();
        var outbox = Outbox();
        var (previous, _) = await LeftBehind(channel, TimeSpan.FromMinutes(2), attempts: 4);
        var (_, fresh) = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        var groups = await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0.AddHours(-1), 2, Ct);
        Assert.Equal(4, Assert.Single(groups, g => g.EventId == previous.ToString()).Attempts);
        Assert.Equal(0, Assert.Single(groups, g => g.Rows.Contains(fresh)).Attempts);
    }

    [Fact]
    public async Task ACrashBeforeRecordingASingletonSendKeepsItsEventIdOnRestart()
    {
        var channel = await AddChannel();
        var outbox = Outbox();
        _ = await LeftBehind(channel, TimeSpan.FromMinutes(1));
        var first = Assert.Single(await outbox.ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0.AddHours(-1), 2, Ct));
        await outbox.MarkSendingAsync(first, T0, Ct);
        _ = await LeftBehind(channel, TimeSpan.Zero);

        var resumed = await Outbox().ClaimAsync(channel, NotificationChannelKind.Webhook, T0, T0.AddHours(-1), 2, Ct);
        Assert.Equal(2, resumed.Count);
        Assert.Equal(first.EventId, resumed[0].EventId);
        Assert.Equal(first.Rows, resumed[0].Rows);
    }
}
