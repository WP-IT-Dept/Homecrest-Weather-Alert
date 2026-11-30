using HomecrestWeatherAlert.Data;
using HomecrestWeatherAlert.Models;
using Microsoft.EntityFrameworkCore;
using Twilio.Rest.Api.V2010.Account;
using Twilio.Types;

namespace HomecrestWeatherAlert.Services;

public record OptOutPollResult(
    int InboundMessagesScanned,
    int OptOutsApplied,
    int OptInsApplied,
    DateTimeOffset PolledAt,
    DateTimeOffset LookbackFrom,
    string? Error);

public class TwilioOptOutPollService
{
    /// <summary>When no prior poll exists, look back this far for inbound STOP/START messages.</summary>
    public static readonly TimeSpan DefaultLookback = TimeSpan.FromDays(7);

    private readonly ApplicationDbContext _db;
    private readonly EmployeeOptOutService _optOut;
    private readonly IntegrationsSettingsService _settings;
    private readonly ILogger<TwilioOptOutPollService> _logger;

    public TwilioOptOutPollService(
        ApplicationDbContext db,
        EmployeeOptOutService optOut,
        IntegrationsSettingsService settings,
        ILogger<TwilioOptOutPollService> logger)
    {
        _db = db;
        _optOut = optOut;
        _settings = settings;
        _logger = logger;
    }

    public async Task<DateTimeOffset?> GetLastPolledAtAsync(CancellationToken cancellationToken = default)
    {
        var state = await _db.OptOutSyncStates.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return state?.LastPolledAt;
    }

    /// <summary>
    /// Returns the single tracked <see cref="OptOutSyncState"/> row (Id = 1), creating it only when
    /// neither the change tracker nor the database already has one. Safe to call multiple times
    /// on the same <see cref="ApplicationDbContext"/> (e.g. before- and after-send polls).
    /// </summary>
    internal async Task<OptOutSyncState> EnsureSyncStateAsync(CancellationToken cancellationToken = default)
    {
        // FindAsync checks the local tracker first, then the database — avoids a second Add
        // when a prior PollAsync in this request already tracked Id = 1 (saved or not).
        var state = await _db.OptOutSyncStates.FindAsync([1], cancellationToken);
        if (state is not null)
        {
            return state;
        }

        state = new OptOutSyncState { Id = 1 };
        _db.OptOutSyncStates.Add(state);
        return state;
    }

    /// <summary>
    /// Lists Messages sent <em>to</em> our From number since the last poll (inbound replies),
    /// applies STOP opt-out and START opt-in keywords, and advances
    /// <see cref="OptOutSyncState.LastPolledAt"/>.
    /// </summary>
    public async Task<OptOutPollResult> PollAsync(CancellationToken cancellationToken = default)
    {
        var polledAt = DateTimeOffset.UtcNow;

        var options = _settings.GetTwilio();
        if (!options.IsConfigured)
        {
            return new OptOutPollResult(0, 0, 0, polledAt, polledAt, "Twilio is not configured.");
        }

        var state = await EnsureSyncStateAsync(cancellationToken);

        var lookbackFrom = state.LastPolledAt?.UtcDateTime
            ?? polledAt.UtcDateTime.Subtract(DefaultLookback);

        try
        {
            TwilioSmsSender.InitializeTwilioClient(options, _logger);

            // Messages addressed TO our Twilio number are inbound replies from employees.
            var messages = await MessageResource.ReadAsync(
                to: new PhoneNumber(options.FromNumber),
                dateSentAfter: lookbackFrom,
                limit: 1000);

            var scanned = 0;
            var optOuts = 0;
            var optIns = 0;

            // Oldest first so a phone's final STOP/START in the window wins.
            var inbound = messages
                .Where(m => m.Direction == MessageResource.DirectionEnum.Inbound)
                .OrderBy(m => m.DateSent ?? DateTime.MinValue)
                .ToList();

            foreach (var message in inbound)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scanned++;

                var from = message.From?.ToString();
                if (string.IsNullOrWhiteSpace(from))
                {
                    continue;
                }

                if (SmsOptOutKeywords.IsOptOut(message.Body))
                {
                    var id = await _optOut.ApplyOptOutAsync(from, cancellationToken);
                    if (id.HasValue)
                    {
                        optOuts++;
                    }

                    continue;
                }

                if (SmsOptInKeywords.IsOptIn(message.Body))
                {
                    var id = await _optOut.ApplyOptInAsync(from, cancellationToken);
                    if (id.HasValue)
                    {
                        optIns++;
                    }
                }
            }

            state.LastPolledAt = polledAt;
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Opt-out/in poll complete: scanned {Scanned} inbound, opt-outs {OptOuts}, opt-ins {OptIns}, lookback from {From:o}.",
                scanned,
                optOuts,
                optIns,
                lookbackFrom);

            return new OptOutPollResult(
                scanned,
                optOuts,
                optIns,
                polledAt,
                new DateTimeOffset(DateTime.SpecifyKind(lookbackFrom, DateTimeKind.Utc)),
                null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Opt-out/in poll failed.");
            return new OptOutPollResult(
                0,
                0,
                0,
                polledAt,
                new DateTimeOffset(DateTime.SpecifyKind(lookbackFrom, DateTimeKind.Utc)),
                ex.Message);
        }
    }
}
