using HomecrestWeatherAlert.Data;
using HomecrestWeatherAlert.Models;
using Microsoft.EntityFrameworkCore;

namespace HomecrestWeatherAlert.Services;

public class EmployeeOptOutService
{
    public const string AddedViaSmsName = "Added via SMS";

    private readonly ApplicationDbContext _db;
    private readonly ILogger<EmployeeOptOutService> _logger;

    public EmployeeOptOutService(ApplicationDbContext db, ILogger<EmployeeOptOutService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Mark the employee matching <paramref name="fromPhone"/> inactive and set OptedOutAt (UTC).
    /// Returns the employee id when a match was updated; null when no match.
    /// </summary>
    public async Task<int?> ApplyOptOutAsync(string? fromPhone, CancellationToken cancellationToken = default)
    {
        var e164 = PhoneNormalizer.ToE164(fromPhone);
        if (e164 is null)
        {
            _logger.LogWarning("Inbound opt-out From number could not be normalized: {From}", PhoneNormalizer.Mask(fromPhone));
            return null;
        }

        var match = await FindByPhoneAsync(e164, cancellationToken);
        if (match is null)
        {
            _logger.LogInformation(
                "Inbound STOP from {Masked} did not match any employee.",
                PhoneNormalizer.Mask(e164));
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        match.IsActive = false;
        match.OptedOutAt ??= now; // keep first opt-out timestamp
        match.UpdatedAt = now;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Employee {EmployeeId} opted out via SMS at {OptedOutAt:o}.",
            match.Id,
            match.OptedOutAt);

        return match.Id;
    }

    /// <summary>
    /// Opt-in via START: if the phone is already in the directory, never create a second row —
    /// set <c>IsActive = true</c> and clear <c>OptedOutAt</c>. Only when the phone is new do we
    /// create an employee named <see cref="AddedViaSmsName"/>. Real Names are not overwritten;
    /// blank/placeholder names become <see cref="AddedViaSmsName"/>.
    /// </summary>
    public async Task<int?> ApplyOptInAsync(string? fromPhone, CancellationToken cancellationToken = default)
    {
        var e164 = PhoneNormalizer.ToE164(fromPhone);
        if (e164 is null)
        {
            _logger.LogWarning("Inbound opt-in From number could not be normalized: {From}", PhoneNormalizer.Mask(fromPhone));
            return null;
        }

        // Match by E.164 first — existing phones are reactivated, never duplicated.
        var match = await FindByPhoneAsync(e164, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        if (match is null)
        {
            var created = new Employee
            {
                Name = AddedViaSmsName,
                Phone = e164,
                PhoneE164 = e164,
                IsActive = true,
                OptedOutAt = null,
                CreatedAt = now,
                UpdatedAt = now
            };
            _db.Employees.Add(created);
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Created employee {EmployeeId} from inbound START ({Masked}).",
                created.Id,
                PhoneNormalizer.Mask(e164));
            return created.Id;
        }

        match.IsActive = true;
        match.OptedOutAt = null;
        if (IsPlaceholderName(match.Name))
        {
            match.Name = AddedViaSmsName;
        }

        match.UpdatedAt = now;
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Employee {EmployeeId} reactivated via inbound START ({Masked}) — no new row created.",
            match.Id,
            PhoneNormalizer.Mask(e164));
        return match.Id;
    }

    internal static bool IsPlaceholderName(string? name) =>
        string.IsNullOrWhiteSpace(name)
        || string.Equals(name.Trim(), AddedViaSmsName, StringComparison.OrdinalIgnoreCase);

    private async Task<Employee?> FindByPhoneAsync(string e164, CancellationToken cancellationToken)
    {
        var employees = await _db.Employees.ToListAsync(cancellationToken);
        return employees.FirstOrDefault(e =>
            string.Equals(e.PhoneE164, e164, StringComparison.OrdinalIgnoreCase)
            || string.Equals(PhoneNormalizer.ToE164(e.Phone), e164, StringComparison.OrdinalIgnoreCase));
    }
}
